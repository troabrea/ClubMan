using System.Net;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using WebVisitas = ClubMan.WebApi.Controllers.VisitasController;
using AppVisitas = ClubMan.AppApi.Controllers.VisitasController;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests : IDisposable
{
    private static readonly Guid PorteroId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ClubManContext _db;
    private readonly HttpContextAccessor _accessor = new() { HttpContext = new DefaultHttpContext() };

    public AccessTests()
    {
        _connection.Open();
        _db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        BalanceTestData.Create(_db);
        _db.Add(new Socio { Id = 1, SocioId = "TEST-1", NumeroCarnet = "TEST-1", EstatusMembresia = EstatusMembresia.Bloqueada });
        _db.Add(new Carnet { CarnetId = "TEST-1", SocioId = 1, Tipo = TipoCarnet.Principal,
            Estatus = EstatusCarnet.Activo, Desde = new DateTime(2000, 1, 1) });
        _db.Add(new UsuarioApp { Id = PorteroId, UsuarioId = "PORTERO-TEST", Rol = "Portero", Activo = true });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Blocked_member_cannot_enter_with_active_card()
    {
        var controller = new WebVisitas(_db, NullLogger<WebVisitas>.Instance, _accessor, new RegistroAccesoService(_db, new AccesoService(_db))) { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };
        var result = await controller.PostVisitaSocio(new Carnet { CarnetId = "TEST-1", SocioId = 1 }, PorteroId);
        Assert.Equal(403, Status(result));
        Assert.Empty(await _db.VisitasSocio.ToListAsync());
        Assert.Empty(await _db.Visitas.ToListAsync());
    }

    [Fact]
    public async Task Proxy_preserves_business_rejection_instead_of_throwing()
    {
        using var client = new HttpClient(new ResponseHandler()) { BaseAddress = new Uri("http://test/") };
        var controller = new AppVisitas(new ClientFactory(client), NullLogger<AppVisitas>.Instance, _accessor) { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };
        var result = await controller.PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId);
        Assert.Equal(403, Status(result));
        Assert.Contains("MEMBERSHIP_BLOCKED", Assert.IsType<ContentResult>(result).Content);
    }

    private static int? Status(IActionResult result) => result switch
    {
        StatusCodeResult status => status.StatusCode,
        ObjectResult obj => obj.StatusCode,
        ContentResult content => content.StatusCode,
        _ => null
    };

    private sealed class ResponseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            { Content = new StringContent("{\"code\":\"MEMBERSHIP_BLOCKED\"}", System.Text.Encoding.UTF8, "application/json") });
    }

    private sealed class ClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public ClientFactory(HttpClient client) => _client = client;
        public HttpClient CreateClient(string name) => _client;
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
