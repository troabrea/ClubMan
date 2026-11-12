using ClubMan.Shared.Events;
using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClubMan.AppApi.Controllers;

[ApiController]
//[Authorize(Roles = "User")]
[AllowAnonymous]
[Route("api/[controller]")]
public class VisitasController : TenantController
{
    private readonly HttpClient _http;
    private readonly ILogger<VisitasController> _logger;

    public VisitasController(IHttpClientFactory factory, ILogger<VisitasController> logger, IHttpContextAccessor httpContextAccessor) : base(httpContextAccessor)
    {
        _http = factory.CreateClient("WebApi");
        _logger = logger;
    }

    [HttpPost("socio/{porteroId:Guid}", Name = "PostVisitaSocio")]
    public async Task<IActionResult> PostVisitaSocio(Carnet carnet, Guid porteroId)
    {
        return await ReenviarAcceso(ct => EnviarJson($"api/Visitas/socio/{porteroId}", carnet, ct));
    }
    
    [HttpPost("socio/adicional/{porteroId:Guid}", Name = "PostVisitaAdicionalSocio")]
    public async Task<IActionResult> PostVisitaAdicionalSocio(VisitaAdicionalSocioRegistradaEvent visitaEvent, Guid porteroId)
    {

        return await ReenviarAcceso(ct => EnviarJson($"api/Visitas/socio/adicional/{porteroId}", visitaEvent, ct));
    }
    
    [HttpPost("socio/invitacion/{invitacionId:Guid}/{porteroId:Guid}", Name = "PostVisitaInvitadoSocio")]
    public async Task<IActionResult> PostVisitaInvitadoSocio(Guid invitacionId, Guid porteroId)
    {
        return await ReenviarAcceso(ct => EnviarJson<object>($"api/Visitas/socio/invitacion/{invitacionId}/{porteroId}", null, ct));
    }

    [HttpPost("salida/{entradaId:Guid}/{porteroId:Guid}")]
    public Task<IActionResult> PostSalida(Guid entradaId, Guid porteroId) => ReenviarAcceso(
        ct => EnviarJson<object>($"api/Visitas/salida/{entradaId}/{porteroId}", null, ct));

    [HttpPost("presencia/desconocida/{entradaId:Guid}/{porteroId:Guid}")]
    public Task<IActionResult> PostPresenciaDesconocida(Guid entradaId, Guid porteroId, CorregirPresenciaDto solicitud) => ReenviarAcceso(
        ct => EnviarJson($"api/Visitas/presencia/desconocida/{entradaId}/{porteroId}", solicitud, ct));

    [HttpGet("presencia/socio/{socioId:long}")]
    public Task<IActionResult> GetPresencia(long socioId) => ReenviarAcceso(
        ct => _http.GetAsync($"api/Visitas/presencia/socio/{socioId}", ct));

    
    [HttpGet("socio/{socioId:long}", Name = "GetVisitasSocioActual")]
    public  async Task<VisitasSocio> GetVisitasSocioActual(long socioId)
    {
        return await _http.GetFromJsonAsync<VisitasSocio>($"api/Visitas/socio/{socioId}");
    }


    [HttpPost("manual")]
    [Produces(typeof(VisitaManual))]
    public async Task<IActionResult> PostVisitaManual(VisitaManual visitaManual)
    {
        return await ReenviarAcceso(ct => EnviarJson("api/Visitas/manual", visitaManual, ct));
    }
    
    private async Task<HttpResponseMessage> EnviarJson<T>(string url, T value, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (value != null) request.Content = System.Net.Http.Json.JsonContent.Create(value);
        if (Request.Headers.TryGetValue("Idempotency-Key", out var clave))
            request.Headers.TryAddWithoutValidation("Idempotency-Key", clave.ToString());
        return await _http.SendAsync(request, ct);
    }

    private async Task<IActionResult> ReenviarAcceso(Func<CancellationToken, Task<HttpResponseMessage>> enviar)
    {
        try
        {
            using var result = await enviar(HttpContext.RequestAborted);
            if ((int)result.StatusCode >= 500 || (int)result.StatusCode < 200 ||
                (int)result.StatusCode is >= 300 and < 400)
                return ErrorRemoto(502, "UPSTREAM_ERROR", "El servicio de acceso no pudo completar la operación.");

            if (result.Headers.TryGetValues("X-Registro-Acceso-Id", out var registroId))
                Response.Headers["X-Registro-Acceso-Id"] = registroId.FirstOrDefault();
            return new ContentResult
            {
                StatusCode = (int)result.StatusCode,
                ContentType = result.Content.Headers.ContentType?.ToString(),
                Content = await result.Content.ReadAsStringAsync(HttpContext.RequestAborted)
            };
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            return ErrorRemoto(504, "UPSTREAM_TIMEOUT", "El servicio de acceso no respondió a tiempo.");
        }
        catch (HttpRequestException)
        {
            return ErrorRemoto(502, "UPSTREAM_UNAVAILABLE", "El servicio de acceso no está disponible.");
        }
    }

    private ObjectResult ErrorRemoto(int status, string code, string message)
    {
        _logger.LogWarning("Fallo de acceso {Code}; referencia {TraceId}", code, HttpContext.TraceIdentifier);
        return StatusCode(status, new AccessErrorDto(code, message, HttpContext.TraceIdentifier));
    }

}
