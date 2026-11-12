using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.Shared.ViewModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClubMan.AppApi.Controllers;

[ApiController]
//[Authorize(Roles = "User")]
[AllowAnonymous]
[Route("api/[controller]")]
public class EventoController : TenantController
{
    private readonly HttpClient _http;
    private readonly ILogger<EventoController> _logger;

    public EventoController(IHttpClientFactory factory, ILogger<EventoController> logger, IHttpContextAccessor httpContextAccessor) : base(httpContextAccessor)
    {
        _http = factory.CreateClient("WebApi");
        _logger = logger;
    }
    
    [HttpGet("{socioId}", Name = "GetEventosSocio")]
    public async Task<IEnumerable<EventoViewModel>> GetSocio(long socioId)
    {
        return await _http.GetFromJsonAsync<List<EventoViewModel>>($"api/Evento/{socioId}");
    }
    
    [HttpGet("hoy", Name = "GetEventosHoy")]
    public async Task<IEnumerable<EventoViewModel>> GetEventosDeHoy()
    {
        return await _http.GetFromJsonAsync<List<EventoViewModel>>($"api/Evento/hoy");
    }
    
    [HttpGet("byId/{eventoId}", Name = "GetEventoById")]
    public async Task<EventoViewModel> GetById(long eventoId)
    {
        return await _http.GetFromJsonAsync<EventoViewModel>($"api/evento/byId/{eventoId}");
    }
    
    [HttpPost(Name = "AddEvento")]
    public async Task<IActionResult> Post([FromBody] EventoDeSocio evento)
    {
        try
        {
            using var result = await _http.PostAsJsonAsync("api/Evento", evento, HttpContext.RequestAborted);
            if (result.IsSuccessStatusCode) return Ok();
            if ((int)result.StatusCode >= 400 && (int)result.StatusCode < 500)
                return new ContentResult { StatusCode = (int)result.StatusCode,
                    ContentType = result.Content.Headers.ContentType?.ToString(),
                    Content = await result.Content.ReadAsStringAsync(HttpContext.RequestAborted) };
            return ErrorServicio(502, "UPSTREAM_ERROR", "El servicio de solicitudes no pudo completar la operación.");
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            return ErrorServicio(504, "UPSTREAM_TIMEOUT", "El servicio de solicitudes no respondió a tiempo.");
        }
        catch (HttpRequestException)
        {
            return ErrorServicio(502, "UPSTREAM_UNAVAILABLE", "El servicio de solicitudes no está disponible.");
        }
    }
    
    private ObjectResult ErrorServicio(int status, string code, string message)
    {
        _logger.LogWarning("Fallo de solicitud {Code}; referencia {TraceId}", code, HttpContext.TraceIdentifier);
        return StatusCode(status, new { code, message, traceId = HttpContext.TraceIdentifier });
    }

}