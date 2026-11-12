using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClubMan.Shared.Dto;
using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using AppVisitas = ClubMan.AppApi.Controllers.VisitasController;
using WebVisitas = ClubMan.WebApi.Controllers.VisitasController;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    private AppVisitas AppController(HttpClient client) => new(new ClientFactory(client), NullLogger<AppVisitas>.Instance, _accessor)
    { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };

    private async Task<IActionResult> SendInvitation(HttpClient client)
    {
        var controller = new ClubMan.AppApi.Controllers.AppEventsController(new ClientFactory(client),
            NullLogger<ClubMan.AppApi.Controllers.AppEventsController>.Instance, _accessor)
            { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };
        return (await controller.AddInvitationRequest(new SolicitarInvitadoEvent(Guid.NewGuid(), "TEST-1",
            CalendarioClub.Ahora, "GUEST-TEST", "Prueba", "", ""))).Result;
    }

    private static Task<IActionResult> SendRoute(AppVisitas controller, string route, Guid portero) => route switch
    {
        "socio" => controller.PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, portero),
        "adicional" => controller.PostVisitaAdicionalSocio(new VisitaAdicionalSocioRegistradaEvent(), portero),
        "invitacion" => controller.PostVisitaInvitadoSocio(Guid.Empty, portero),
        "manual" => controller.PostVisitaManual(new VisitaManual()),
        "salida" => controller.PostSalida(Guid.Empty, portero),
        "presencia" => controller.GetPresencia(1),
        "corregir-presencia" => controller.PostPresenciaDesconocida(Guid.Empty, portero, new CorregirPresenciaDto("Verificar")),
        _ => throw new ArgumentException(nameof(route))
    };

    [Theory]
    [InlineData("socio")]
    [InlineData("adicional")]
    [InlineData("invitacion")]
    [InlineData("manual")]
    [InlineData("crear-invitacion")]
    [InlineData("salida")]
    [InlineData("presencia")]
    [InlineData("corregir-presencia")]
    public async Task Every_proxy_route_preserves_status_content_type_and_body(string route)
    {
        const string body = "{\"code\":\"CARD_BLOCKED\",\"message\":\"Bloqueado\",\"traceId\":\"web-trace\"}";
        var handler = new DelegateHandler(() => new HttpResponseMessage(HttpStatusCode.Forbidden)
        { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var result = Assert.IsType<ContentResult>(route == "crear-invitacion"
            ? await SendInvitation(client) : await SendRoute(AppController(client), route, PorteroId));
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(body, result.Content);
        Assert.Equal("application/json; charset=utf-8", result.ContentType);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(200, "", false)]
    [InlineData(200, "{\"id\":\"saved-visit\"}", false)]
    [InlineData(400, "Documento requerido", false)]
    [InlineData(404, "Carnet no encontrado", false)]
    [InlineData(409, "Invitación utilizada", false)]
    [InlineData(400, "Documento requerido", true)]
    [InlineData(409, "Invitación utilizada", true)]
    public async Task Proxy_keeps_success_and_other_business_responses(int status, string body, bool invitation)
    {
        using var client = new HttpClient(new DelegateHandler(() => new HttpResponseMessage((HttpStatusCode)status)
        { Content = new StringContent(body) })) { BaseAddress = new Uri("http://test/") };
        var result = Assert.IsType<ContentResult>(invitation ? await SendInvitation(client)
            : await AppController(client).PostVisitaManual(new VisitaManual()));
        Assert.Equal(status, result.StatusCode);
        Assert.Equal(body, result.Content);
    }

    [Theory]
    [InlineData("http", 502, "UPSTREAM_UNAVAILABLE", false)]
    [InlineData("timeout", 504, "UPSTREAM_TIMEOUT", false)]
    [InlineData("server", 502, "UPSTREAM_ERROR", false)]
    [InlineData("http", 502, "UPSTREAM_UNAVAILABLE", true)]
    [InlineData("timeout", 504, "UPSTREAM_TIMEOUT", true)]
    [InlineData("server", 502, "UPSTREAM_ERROR", true)]
    public async Task Transport_errors_are_safe_and_never_retried(string failure, int status, string code, bool invitation)
    {
        var handler = new DelegateHandler(() => failure switch
        {
            "http" => throw new HttpRequestException("private transport details"),
            "timeout" => throw new TaskCanceledException("private timeout details"),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
                { Content = new StringContent("private SQL details") }
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var result = invitation ? await SendInvitation(client)
            : await AppController(client).PostVisitaSocio(new Carnet(), PorteroId);
        Rejected(result, status, code);
        var error = (AccessErrorDto)((ObjectResult)result).Value;
        Assert.DoesNotContain("private", JsonSerializer.Serialize(error));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Caller_cancellation_is_not_reported_as_upstream_timeout(bool invitation)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        _accessor.HttpContext.RequestAborted = cancellation.Token;
        using var client = new HttpClient(new DelegateHandler(() => throw new OperationCanceledException()))
        { BaseAddress = new Uri("http://test/") };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invitation ? SendInvitation(client)
            : AppController(client).PostVisitaManual(new VisitaManual()));
    }

    [Fact]
    public async Task Invitation_proxy_keeps_created_body_and_location()
    {
        var invitation = new InvitacionDeSocio { Id = Guid.NewGuid(), SocioId = 1, NombreCompleto = "Prueba" };
        var handler = new DelegateHandler(() => new HttpResponseMessage(HttpStatusCode.Created)
            { Content = JsonContent.Create(invitation) });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var result = Assert.IsType<CreatedResult>(await SendInvitation(client));
        Assert.Equal(201, result.StatusCode);
        Assert.Equal($"invitaciones/{invitation.Id}", result.Location);
        Assert.Equal(invitation.Id, Assert.IsType<InvitacionDeSocio>(result.Value).Id);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(false, "MEMBERSHIP_BLOCKED", false)]
    [InlineData(true, "MEMBERSHIP_BALANCE_BLOCKED", false)]
    [InlineData(false, "MEMBERSHIP_BLOCKED", true)]
    [InlineData(true, "MEMBERSHIP_BALANCE_BLOCKED", true)]
    public async Task Http_pipeline_returns_json_rejection_from_webapi_through_appapi(bool pendingBalances, string expectedCode, bool invitation)
    {
        if (pendingBalances)
        {
            await UpdateMember(EstatusMembresia.Activa);
            await ThreePendingInvoices();
        }
        using var web = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddDbContext<ClubManContext>(options => options.UseSqlite(_connection));
            services.AddScoped<AccesoService>();
            services.AddScoped<RegistroAccesoService>();
            services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                .AddApplicationPart(typeof(WebVisitas).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var upstream = web.CreateClient();
        using var mobile = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton<IHttpClientFactory>(new ClientFactory(upstream));
            services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                .AddApplicationPart(typeof(AppVisitas).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var client = mobile.CreateClient();
        using var response = invitation
            ? await client.PostAsJsonAsync("/api/AppEvents/SolicitarInvitacion", new SolicitarInvitadoEvent(Guid.NewGuid(),
                "TEST-1", CalendarioClub.Ahora, "GUEST-TEST", "Prueba", "", ""))
            : await client.PostAsJsonAsync($"/api/Visitas/socio/{PorteroId}", new { carnetId = "TEST-1", socioId = 999 });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType.MediaType);
        var error = await response.Content.ReadFromJsonAsync<AccessErrorDto>();
        Assert.Equal(expectedCode, error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.TraceId));
        await NoVisits();
        Assert.Empty(await _db.InvitacionesDeSocio.ToListAsync());
    }

    [Fact]
    public async Task Proxy_forwards_operation_key_on_the_individual_request()
    {
        var handler = new KeyHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        _accessor.HttpContext.Request.Headers["Idempotency-Key"] = "request-key";
        await AppController(client).PostVisitaSocio(new Carnet(), PorteroId);
        Assert.Equal("request-key", Assert.Single(handler.Keys));
        Assert.False(client.DefaultRequestHeaders.Contains("Idempotency-Key"));
    }

    private sealed class KeyHandler : HttpMessageHandler
    {
        public List<string> Keys { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class DelegateHandler : HttpMessageHandler
    {
        private readonly Func<HttpResponseMessage> _respond;
        public int Calls { get; private set; }
        public DelegateHandler(Func<HttpResponseMessage> respond) => _respond = respond;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_respond());
        }
    }
}
