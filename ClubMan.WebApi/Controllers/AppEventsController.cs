using System.Text;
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
[AllowAnonymous]
[Route("api/[controller]")]
public class SmsController : TenantController
{
    private readonly ILogger<SmsController> _logger;
    private readonly IHttpClientFactory _clientFactory;
    private readonly AppSettings _appSettings;
    
    public SmsController(IConfiguration configuration, ILogger<SmsController> logger, IHttpClientFactory clientFactory, IHttpContextAccessor httpContextAccessor) : base(httpContextAccessor)
    {
        _logger = logger;
        _clientFactory = clientFactory;
        _appSettings = configuration.GetSection(AppSettings.ConfigKey).Get<AppSettings>();    
    }
    [HttpPost("SolicitarLoginPin")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult> SolicitarLoginPin(SmsDto smsDto)
    {
        if(!ModelState.IsValid) return BadRequest(ModelState);
        //
        var req = new SmsRequestDto()
        {
            ClientKey = _appSettings.SmsApiKey,
            ClientId = _appSettings.SmsPlataform,
            Celular = smsDto.Celular,
            Mensaje = smsDto.Mensaje,
            Referencia = "LoginPin_" + Guid.NewGuid().ToString(),
        };
        var httpClient = _clientFactory.CreateClient();
        httpClient.BaseAddress = new Uri( _appSettings.SmsApiUrl );
        var json = System.Text.Json.JsonSerializer.Serialize(req);
        _logger.LogInformation(json);
        var data = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await httpClient.PostAsync(
            "SmsInternal", data);

        response.EnsureSuccessStatusCode();
        
        return Ok();
    }
}

[ApiController]
//[Authorize(Roles = "User")]
[AllowAnonymous]
[Route("api/[controller]")]
public class AppEventsController : TenantController
{
    private readonly ClubManContext _db;
    private readonly ILogger<AppEventsController> _logger;
    private readonly AccesoService _acceso;
    private readonly RegistroAccesoService _registro;

    public AppEventsController(ClubManContext db, ILogger<AppEventsController> logger, IHttpContextAccessor httpContextAccessor, AccesoService acceso, RegistroAccesoService registro) : base(httpContextAccessor)
    {
        _db = db;
        _logger = logger;
        _acceso = acceso;
        _registro = registro;
    }
    
    #region Invitados
    
    [HttpPost("SolicitarInvitacion", Name = "SolicitarInvitacion")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [Produces(typeof(InvitacionDeSocio))]
    public async Task<ActionResult<InvitacionDeSocio>> AddInvitationRequest([FromBody] SolicitarInvitadoEvent solicitudInvitado)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }
        //
        var (carnet, rechazo) = await _acceso.ValidaCarnetAsync(solicitudInvitado.CarnetId);
        if (rechazo != null)
            return StatusCode(rechazo.StatusCode, new AccessErrorDto(rechazo.Code, rechazo.Message, HttpContext.TraceIdentifier));
        var socio = await _db.Socios.FindAsync(carnet.SocioId);
        var identidad = IdentidadAcceso.Normalizar(solicitudInvitado.NumeroIdentidad);
        if (string.IsNullOrEmpty(identidad)) return BadRequest("El invitado requiere documento de identidad.");
        if (await _registro.EntradasInvitadoAsync(identidad, solicitudInvitado.FechaHora.Year, solicitudInvitado.FechaHora.Month)
            >= RegistroAccesoService.LimiteMensualInvitado)
            return BadRequest("Límite de dos entradas mensuales para este invitado alcanzado.");

        var policy = await _db.Politicas.FirstOrDefaultAsync();
        if (policy != null)
        {
            
            // Invitados mismo día
            if (policy.InvitadosPorDia > 0)
            {
                var fechaHoraInicio = solicitudInvitado.FechaHora.Date;
                var fechaHoraFin = solicitudInvitado.FechaHora.Date.AddHours(23).AddMinutes(59).AddSeconds(59);
                var invitadosTotal = await _db.InvitacionesDeSocio.CountAsync(x =>
                    x.SocioId == carnet.SocioId && x.FechaHoraVisita >= fechaHoraInicio &&
                    x.FechaHoraVisita <= fechaHoraFin);
                if (invitadosTotal >= policy.InvitadosPorDia)
                {
                    return BadRequest("Límite de invitados para este día alcanzado");
                }
            }
            
        }
        //
        var invitacion = new InvitacionDeSocio()
        {
            Id = Guid.NewGuid(),
            SolicitudId = solicitudInvitado.SolicitudId,
            SocioId = socio.Id,
            FechaHora = CalendarioClub.Ahora,
            NumeroIdentidad = solicitudInvitado.NumeroIdentidad,
            Estatus = EstatusInvitacion.Sometida,
            Email = solicitudInvitado.Email,
            WhatsApp = solicitudInvitado.WhatsApp,
            NombreCompleto = solicitudInvitado.Nombre,
            NumeroCarnet = solicitudInvitado.CarnetId,
            FechaHoraVisita = solicitudInvitado.FechaHora
        };
        _db.Add(invitacion);
        //
        await _db.SaveChangesAsync();
        return Created($"invitaciones/{invitacion.Id.ToString()}", invitacion);
    }
    
    [HttpDelete("RemoverInvitacion/{invitacionId:Guid}", Name = "RemoverInvitacion")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Produces(typeof(InvitacionDeSocio))]
    public async Task<ActionResult<InvitacionDeSocio>> RemoveInvitationRequest(Guid invitacionId)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }
        //
        var invitacion = await _db.InvitacionesDeSocio.FindAsync(invitacionId);
        if (invitacion == null)
        {
            return NotFound();
        }
        //
        if (invitacion.Estatus != EstatusInvitacion.Sometida)
        {
            return BadRequest();
        }
        _db.Remove(invitacion);
        //
        await _db.SaveChangesAsync();
        return Ok();
    }
    
    #endregion
    
    #region Eventos

    

    #endregion
    
}