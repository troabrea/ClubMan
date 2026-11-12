using ClubMan.Shared.Dto;
using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Controllers;

[ApiController]
//[Authorize(Roles = "User")]
[AllowAnonymous]
[Route("api/[controller]")]
public class VisitasController : TenantController
{
    private readonly ClubManContext _db;
    private readonly ILogger<VisitasController> _logger;
    private readonly RegistroAccesoService _registro;

    public VisitasController(ClubManContext db, ILogger<VisitasController> logger, IHttpContextAccessor httpContextAccessor, RegistroAccesoService registro) : base(httpContextAccessor)
    {
        _db = db;
        _logger = logger;
        _registro = registro;
    }

    [HttpPost("socio/{porteroId:Guid}", Name = "PostVisitaSocio")]
    public Task<IActionResult> PostVisitaSocio(Carnet carnet, Guid porteroId) => Responder(
        _registro.CarnetAsync(carnet?.CarnetId, porteroId, ClaveOperacion, HttpContext.RequestAborted));

    [HttpPost("socio/adicional/{porteroId:Guid}", Name = "PostVisitaAdicionalSocio")]
    public Task<IActionResult> PostVisitaAdicionalSocio(VisitaAdicionalSocioRegistradaEvent solicitud, Guid porteroId) => Responder(
        _registro.AdicionalAsync(solicitud, porteroId, ClaveOperacion, HttpContext.RequestAborted));

    [HttpPost("socio/invitacion/{invitacionId:Guid}/{porteroId:Guid}", Name = "PostVisitaInvitadoSocio")]
    public Task<IActionResult> PostVisitaInvitadoSocio(Guid invitacionId, Guid porteroId) => Responder(
        _registro.InvitadoAsync(invitacionId, porteroId, ClaveOperacion, HttpContext.RequestAborted));

    [HttpPost("salida/{entradaId:Guid}/{porteroId:Guid}")]
    public Task<IActionResult> PostSalida(Guid entradaId, Guid porteroId) => Responder(
        _registro.SalidaAsync(entradaId, porteroId, ClaveOperacion, ct: HttpContext.RequestAborted));

    [HttpPost("presencia/desconocida/{entradaId:Guid}/{porteroId:Guid}")]
    public Task<IActionResult> PostPresenciaDesconocida(Guid entradaId, Guid porteroId, CorregirPresenciaDto solicitud) => Responder(
        _registro.SalidaAsync(entradaId, porteroId, ClaveOperacion, solicitud?.Motivo, true, HttpContext.RequestAborted));

    [HttpGet("presencia/socio/{socioId:long}")]
    public async Task<IActionResult> GetPresencia(long socioId, [FromServices] PresenciaService presencia)
    {
        if (!await _db.Socios.AnyAsync(x => x.Id == socioId, HttpContext.RequestAborted)) return NotFound();
        return Ok(await presencia.ConsultarAsync(socioId, DateTime.UtcNow, HttpContext.RequestAborted));
    }

    [HttpGet(Name = "GetResumenVisitas")]
    public async Task<IReadOnlyList<Visitas>> GetVisitas()
    {
        var visitas =await  _db.Visitas
            .OrderByDescending(x => x.Ano)
            .ThenByDescending(x => x.Mes)
            .Take(3)
            .ToListAsync();
        return visitas;
    }
    
    [HttpGet("rango/{ano:int}/{mes:int}", Name = "GetVisitasRango")]
    public async Task<VisitaReportDto> GetVisitasRango(int ano, int mes)
    {
        var socios = await _db.VisitasSocio.Where(x => x.Ano == ano && x.Mes == mes).ToListAsync();
        var invitados = await _db.VisitasInvitado.Where(x => x.Ano == ano && x.Mes == mes).ToListAsync();
        var manuales = await _db.VisitasManuales.Where(x => x.FechaHora.Year == ano && x.FechaHora.Month == mes).ToListAsync();

        return new VisitaReportDto()
        {
            Ano = ano,
            Mes = mes,
            VisitasSocios = socios,
            VisitasInvitados = invitados,
            VisitasManuales = manuales,

        };
    }
    
    [HttpGet("socio/{socioId:long}", Name = "GetVisitasSocioActual")]
    public  async Task<VisitasSocio> GetVisitasSocioActual(long socioId)
    {
        var ahora = CalendarioClub.Ahora;
        var periodoId = ahora.ToString("yyyy_MM");
        var visitaId = $"{socioId}_{periodoId}";
        
        var result = await _db.FindAsync<VisitasSocio>(visitaId);
        if (result == null)
        {
            result = new()
            {
                Ano = ahora.Year,
                Mes = ahora.Month,
                Id = visitaId,
                SocioId = socioId
            };
        }
        return result;
    }


    [HttpPost("manual")]
    [Produces(typeof(VisitaManual))]
    public Task<IActionResult> PostVisitaManual(VisitaManual visita)
    {
        if (!ModelState.IsValid) return Task.FromResult<IActionResult>(BadRequest(ModelState));
        if (!Guid.TryParse(visita?.PorteroId, out var porteroId))
            return Task.FromResult<IActionResult>(Denegar(new(400, "PORTER_REQUIRED", "Debe indicar el portero.")));
        return Responder(_registro.ManualAsync(visita, porteroId, ClaveOperacion, HttpContext.RequestAborted));
    }

    [HttpGet("detalle/{ano:int}/{mes:int}")]
    public async Task<IActionResult> GetDetalle(int ano, int mes, int pagina = 1, int tamano = 50, long? socioId = null)
    {
        if (ano < 1 || ano > 9998 || mes < 1 || mes > 12 || pagina < 1 || pagina > 1000000 || tamano < 1 || tamano > 200)
            return BadRequest("Período o paginación inválidos.");
        var periodo = $"{ano:D4}_{mes:D2}";
        var query = _db.RegistrosAcceso.AsNoTracking().Where(x => x.Periodo == periodo && x.Movimiento == MovimientoAcceso.Entrada);
        if (socioId.HasValue) query = query.Where(x => x.SocioId == socioId.Value);
        var total = await query.CountAsync(HttpContext.RequestAborted);
        var items = await query.OrderByDescending(x => x.FechaHoraUtc).ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .Select(x => new RegistroAccesoDto(x.Id, x.FechaHoraUtc, x.SocioId, x.CarnetId, x.TipoPersona,
                x.ReferenciaPersonaId, x.NumeroIdentidad, x.Nombre, x.PorteroId, x.InvitacionId,
                _db.Socios.Where(s => s.Id == x.SocioId).Select(s => s.Nombre).FirstOrDefault()))
            .ToListAsync(HttpContext.RequestAborted);
        return Ok(new PaginaAccesosDto(total, pagina, tamano, items));
    }

    private string ClaveOperacion => Request.Headers.TryGetValue("Idempotency-Key", out var clave) ? clave.ToString() : null;

    private async Task<IActionResult> Responder(Task<ResultadoRegistroAcceso> operacion)
    {
        var resultado = await operacion;
        if (resultado.Rechazo != null) return Denegar(resultado.Rechazo);
        if (resultado.RegistroId.HasValue) Response.Headers["X-Registro-Acceso-Id"] = resultado.RegistroId.Value.ToString();
        return resultado.VisitaManual == null ? Ok() : Ok(resultado.VisitaManual);
    }

    private ObjectResult Denegar(RechazoAcceso rechazo)
    {
        _logger.LogInformation("Acceso rechazado {Code}; referencia {TraceId}", rechazo.Code, HttpContext.TraceIdentifier);
        return StatusCode(rechazo.StatusCode,
            new AccessErrorDto(rechazo.Code, rechazo.Message, HttpContext.TraceIdentifier));
    }
}
