using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;
using ClubMan.Shared.Dto;
using Microsoft.Extensions.Options;

namespace ClubMan.WebApi.Services;

public record ResultadoRegistroAcceso(RechazoAcceso Rechazo = null, VisitaManual VisitaManual = null, Guid? RegistroId = null);

public class RegistroAccesoService
{
    public const int LimiteMensualInvitado = 2;
    private readonly ClubManContext _db;
    private readonly AccesoService _acceso;
    private readonly Func<DateTime> _utcNow;
    private readonly PresenciaService _presencia;

    public RegistroAccesoService(ClubManContext db, AccesoService acceso, Func<DateTime> utcNow = null,
        IOptions<PresenciaOptions> presencia = null)
    {
        _db = db;
        _acceso = acceso;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _presencia = new PresenciaService(db, presencia);
    }

    public Task<ResultadoRegistroAcceso> CarnetAsync(string carnetId, Guid porteroId, string clave,
        CancellationToken ct = default) => EjecutarAsync(JsonSerializer.Serialize(new { Tipo = "carnet", CarnetId = carnetId }), porteroId, clave, async registro =>
    {
        var (carnet, rechazo) = await _acceso.ValidaCarnetAsync(carnetId, CalendarioClub.DesdeUtc(registro.FechaHoraUtc));
        if (rechazo != null) return new(rechazo);
        CopiarCarnet(registro, carnet);
        registro.TipoPersona = carnet.Tipo switch
        {
            TipoCarnet.Principal => TipoPersonaAcceso.Socio,
            TipoCarnet.Dependiente => TipoPersonaAcceso.Dependiente,
            TipoCarnet.Huesped => TipoPersonaAcceso.Huesped,
            TipoCarnet.Adicional => TipoPersonaAcceso.Adicional,
            _ => throw new InvalidOperationException("Tipo de carnet no validado.")
        };
        await ContabilizarCarnetAsync(registro, carnet.Tipo, ct);
        return new();
    }, ct);

    public Task<ResultadoRegistroAcceso> AdicionalAsync(VisitaAdicionalSocioRegistradaEvent solicitud,
        Guid porteroId, string clave, CancellationToken ct = default) => EjecutarAsync(
        JsonSerializer.Serialize(new { Tipo = "adicional", solicitud?.CarnetId, Identidad = solicitud?.NumeroIndentidad?.Trim() }), porteroId, clave, async registro =>
    {
        var (carnet, rechazo) = await _acceso.ValidaCarnetAsync(solicitud?.CarnetId, CalendarioClub.DesdeUtc(registro.FechaHoraUtc));
        if (rechazo != null) return new(rechazo);
        var identidad = solicitud.NumeroIndentidad?.Trim();
        var adicional = await _db.Socios.Where(x => x.Id == carnet.SocioId).SelectMany(x => x.Adicionales)
            .Where(x => x.NumeroIdentidad == identidad && x.Estatus == EstatusMovimiento.Aprobado)
            .Select(x => new { x.Id, x.Nombre, x.NumeroIdentidad }).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(identidad) || adicional == null)
            return new(new(403, "ADDITIONAL_NOT_AUTHORIZED", "El adicional no está autorizado para este socio."));
        CopiarCarnet(registro, carnet);
        registro.TipoPersona = TipoPersonaAcceso.Adicional;
        registro.ReferenciaPersonaId = adicional.Id;
        registro.Nombre = adicional.Nombre;
        registro.NumeroIdentidad = adicional.NumeroIdentidad;
        await ContabilizarCarnetAsync(registro, TipoCarnet.Adicional, ct);
        return new();
    }, ct);

    public Task<ResultadoRegistroAcceso> InvitadoAsync(Guid invitacionId, Guid porteroId, string clave,
        CancellationToken ct = default) => EjecutarAsync(JsonSerializer.Serialize(new { Tipo = "invitacion", InvitacionId = invitacionId }), porteroId, clave, async registro =>
    {
        var invitacion = await _db.InvitacionesDeSocio.FindAsync(new object[] { invitacionId }, ct);
        if (invitacion == null) return new(new(404, "INVITATION_NOT_FOUND", "Invitación no encontrada."));
        if (invitacion.Estatus != EstatusInvitacion.Sometida)
            return new(new(409, "INVITATION_NOT_AVAILABLE", "La invitación ya fue utilizada o no está disponible."));
        var rechazo = await _acceso.ValidaSocioAsync(invitacion.SocioId);
        if (rechazo != null) return new(rechazo);
        var (carnet, rechazoCarnet) = await _acceso.ValidaCarnetAsync(invitacion.NumeroCarnet, CalendarioClub.DesdeUtc(registro.FechaHoraUtc));
        if (rechazoCarnet != null) return new(rechazoCarnet);
        if (carnet.SocioId != invitacion.SocioId)
            return new(new(403, "INVITATION_HOST_MISMATCH", "La invitación no corresponde al carnet del anfitrión."));
        if (_presencia.ExigirAnfitrion)
        {
            var presencia = await _presencia.ConsultarAsync(invitacion.SocioId, registro.FechaHoraUtc, ct);
            if (presencia.Estado != EstadoPresencia.Dentro)
                return new(new(presencia.Codigo == "PRESENCE_NOT_CONFIGURED" ? 503 : 403, presencia.Codigo,
                    presencia.Estado == EstadoPresencia.Fuera ? "El anfitrión no está en el club." : "No se pudo confirmar la presencia del anfitrión."));
        }
        var identidad = IdentidadAcceso.Normalizar(invitacion.NumeroIdentidad);
        if (string.IsNullOrEmpty(identidad))
            return new(new(400, "GUEST_IDENTITY_REQUIRED", "El invitado requiere un documento de identidad para controlar sus entradas."));
        var fechaLocal = CalendarioClub.DesdeUtc(registro.FechaHoraUtc);
        if (await EntradasInvitadoAsync(identidad, fechaLocal.Year, fechaLocal.Month, ct) >= LimiteMensualInvitado)
            return new(new(403, "GUEST_MONTHLY_LIMIT_REACHED", "El invitado ya utilizó sus dos entradas de este mes."));

        CopiarCarnet(registro, carnet);
        registro.TipoPersona = TipoPersonaAcceso.Invitado;
        registro.ReferenciaPersonaId = null;
        registro.NumeroIdentidad = invitacion.NumeroIdentidad;
        registro.Nombre = invitacion.NombreCompleto;
        registro.InvitacionId = invitacion.Id;
        var socioVisita = await VisitaSocioAsync(registro, ct);
        var evento = new VisitaInvitadoSocioRegistradaEvent { SocioId = carnet.SocioId, FechaHora = fechaLocal };
        socioVisita.Apply(evento);
        (await VisitaMesAsync(registro, ct)).Apply(evento);
        var idInvitado = $"{identidad}_{registro.Periodo}";
        var visitasInvitado = await _db.VisitasInvitado.FindAsync(new object[] { idInvitado }, ct);
        if (visitasInvitado == null)
        {
            visitasInvitado = new VisitasInvitado { Id = idInvitado };
            _db.Add(visitasInvitado);
        }
        visitasInvitado.Apply(new VisitaInvitadoRegistradaEvent { NumeroIdentidad = identidad, FechaHora = fechaLocal });
        invitacion.Estatus = EstatusInvitacion.Utilizada;
        invitacion.FechaHoraVisita = fechaLocal;
        return new();
    }, ct);

    public Task<ResultadoRegistroAcceso> ManualAsync(VisitaManual visita, Guid porteroId, string clave,
        CancellationToken ct = default) => EjecutarAsync("manual\n" + System.Text.Json.JsonSerializer.Serialize(visita),
        porteroId, clave, async registro =>
    {
        var rechazo = await _acceso.ValidaManualAsync(visita.NumeroIdentidad);
        if (rechazo != null) return new(rechazo);
        visita = visita with { Id = Guid.NewGuid().ToString(), FechaHora = CalendarioClub.DesdeUtc(registro.FechaHoraUtc),
            PorteroId = porteroId.ToString() };
        _db.Add(visita);
        registro.TipoPersona = TipoPersonaAcceso.Manual;
        registro.NumeroIdentidad = visita.NumeroIdentidad;
        registro.Nombre = visita.Nombre;
        registro.VisitaManualId = visita.Id;
        return new(null, visita);
    }, ct);

    public async Task<int> EntradasInvitadoAsync(string identidad, int ano, int mes, CancellationToken ct = default)
    {
        // Existing monthly aggregates include entries predating the individual ledger.
        var visitas = await _db.VisitasInvitado.AsNoTracking().Where(x => x.Ano == ano && x.Mes == mes)
            .Select(x => new { x.NumeroIdentidad, x.Cantidad }).ToListAsync(ct);
        return visitas.Where(x => IdentidadAcceso.Normalizar(x.NumeroIdentidad) == identidad).Sum(x => x.Cantidad);
    }

    public Task<ResultadoRegistroAcceso> SalidaAsync(Guid entradaId, Guid porteroId, string clave,
        string motivo = null, bool desconocida = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clave))
            return Task.FromResult(new ResultadoRegistroAcceso(new(400, "OPERATION_KEY_REQUIRED", "La salida o corrección requiere clave de operación.")));
        if (desconocida && (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length > 500))
            return Task.FromResult(new ResultadoRegistroAcceso(new(400, "PRESENCE_REASON_REQUIRED", "Indique un motivo de hasta 500 caracteres.")));
        return EjecutarAsync(JsonSerializer.Serialize(new { Tipo = desconocida ? "presencia-desconocida" : "salida", EntradaId = entradaId,
            Motivo = desconocida ? motivo.Trim() : null }), porteroId, clave, async registro =>
        {
            var entrada = await _db.RegistrosAcceso.AsNoTracking().SingleOrDefaultAsync(x => x.Id == entradaId, ct);
            if (entrada == null || entrada.Movimiento != MovimientoAcceso.Entrada)
                return new(new(404, "ENTRY_NOT_FOUND", "Entrada no encontrada."));
            if (registro.FechaHoraUtc < entrada.FechaHoraUtc)
                return new(new(503, "ACCESS_CLOCK_ERROR", "La hora del servidor es anterior a la entrada; revise la operación."));
            if (await _db.RegistrosAcceso.AnyAsync(x => x.EntradaId == entradaId &&
                    (x.Movimiento == MovimientoAcceso.Salida || desconocida), ct))
                return new(new(409, "ENTRY_ALREADY_CLOSED", "La entrada ya tiene salida o corrección de presencia."));
            registro.Movimiento = desconocida ? MovimientoAcceso.PresenciaDesconocida : MovimientoAcceso.Salida;
            registro.EntradaId = entrada.Id;
            registro.Motivo = desconocida ? motivo.Trim() : null;
            registro.SocioId = entrada.SocioId;
            registro.CarnetId = entrada.CarnetId;
            registro.TipoPersona = entrada.TipoPersona;
            registro.ReferenciaPersonaId = entrada.ReferenciaPersonaId;
            registro.NumeroIdentidad = entrada.NumeroIdentidad;
            registro.Nombre = entrada.Nombre;
            registro.InvitacionId = entrada.InvitacionId;
            return new();
        }, ct);
    }

    private async Task<ResultadoRegistroAcceso> EjecutarAsync(string operacion, Guid porteroId, string clave,
        Func<RegistroAcceso, Task<ResultadoRegistroAcceso>> registrar, CancellationToken ct)
    {
        if (clave != null && (string.IsNullOrWhiteSpace(clave) || clave.Length > 128))
            return new(new(400, "INVALID_OPERATION_KEY", "La clave de operación debe tener entre 1 y 128 caracteres."));
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            // The monthly aggregates are shared writers. Serialize their read/modify/write across SQL Server instances.
            if (!await BloqueoTransaccional.TomarAsync(_db, "ClubMan:RegistroAcceso", ct))
                return new(new(503, "ACCESS_BUSY", "El servicio de acceso está ocupado; consulte el resultado antes de reintentar."));
            var rechazo = await _acceso.ValidaPorteroAsync(porteroId);
            if (rechazo != null) return new(rechazo);
            var huella = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{porteroId:D}\n{operacion}")));
            if (clave != null)
            {
                var previo = await _db.RegistrosAcceso.AsNoTracking().SingleOrDefaultAsync(x => x.ClaveOperacion == clave, ct);
                if (previo != null)
                {
                    if (previo.HuellaOperacion != huella)
                        return new(new(409, "OPERATION_KEY_CONFLICT", "La clave ya se utilizó para otra operación."));
                    return new(null, previo.VisitaManualId == null ? null :
                        await _db.VisitasManuales.FindAsync(new object[] { previo.VisitaManualId }, ct), previo.Id);
                }
            }
            var utc = DateTime.SpecifyKind(_utcNow(), DateTimeKind.Utc);
            var registro = new RegistroAcceso { PorteroId = porteroId, ClaveOperacion = clave, HuellaOperacion = huella,
                FechaHoraUtc = utc, Periodo = CalendarioClub.DesdeUtc(utc).ToString("yyyy_MM") };
            var resultado = await registrar(registro);
            if (resultado.Rechazo != null) return resultado;
            _db.Add(registro);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return resultado with { RegistroId = registro.Id };
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    private static void CopiarCarnet(RegistroAcceso registro, Carnet carnet)
    {
        registro.SocioId = carnet.SocioId;
        registro.CarnetId = carnet.CarnetId;
        registro.ReferenciaPersonaId = carnet.ReferenciaId;
        registro.NumeroIdentidad = carnet.NumeroIdentidad;
        registro.Nombre = carnet.Nombre;
    }

    private async Task ContabilizarCarnetAsync(RegistroAcceso registro, TipoCarnet tipo, CancellationToken ct)
    {
        var fecha = CalendarioClub.DesdeUtc(registro.FechaHoraUtc);
        (await VisitaSocioAsync(registro, ct)).Apply(new VisitaCarnetRegistradaEvent
            { SocioId = registro.SocioId.Value, TipoCarnet = tipo, FechaHora = fecha });
        (await VisitaMesAsync(registro, ct)).Apply(new VisitaSocioRegistradaEvent { TipoCarnet = tipo, FechaHora = fecha });
    }

    private async Task<VisitasSocio> VisitaSocioAsync(RegistroAcceso registro, CancellationToken ct)
    {
        var id = $"{registro.SocioId}_{registro.Periodo}";
        var visita = await _db.VisitasSocio.FindAsync(new object[] { id }, ct);
        if (visita != null) return visita;
        visita = new VisitasSocio { Id = id };
        _db.Add(visita);
        return visita;
    }

    private async Task<Visitas> VisitaMesAsync(RegistroAcceso registro, CancellationToken ct)
    {
        var visita = await _db.Visitas.FindAsync(new object[] { registro.Periodo }, ct);
        if (visita != null) return visita;
        visita = new Visitas { Id = registro.Periodo };
        _db.Add(visita);
        return visita;
    }
}
