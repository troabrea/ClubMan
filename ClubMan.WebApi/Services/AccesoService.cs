using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Services;

public record RechazoAcceso(int StatusCode, string Code, string Message);

public class AccesoService
{
    private readonly ClubManContext _db;

    public AccesoService(ClubManContext db) => _db = db;

    public async Task<RechazoAcceso> ValidaPorteroAsync(Guid porteroId)
    {
        if (porteroId == Guid.Empty)
            return new(400, "PORTER_REQUIRED", "Debe indicar el portero.");
        var autorizado = await _db.UsuariosApp.AnyAsync(x => x.Id == porteroId && x.Activo && x.Rol.ToUpper() == "PORTERO");
        return autorizado ? null : new(403, "PORTER_NOT_AUTHORIZED", "El operador no es un portero activo.");
    }

    public async Task<(Carnet Carnet, RechazoAcceso Rechazo)> ValidaCarnetAsync(string carnetId, DateTime? fechaLocal = null)
    {
        if (string.IsNullOrWhiteSpace(carnetId))
            return (null, new(400, "CARD_REQUIRED", "Debe indicar el carnet."));

        var carnet = await _db.Carnets.AsNoTracking().SingleOrDefaultAsync(x => x.CarnetId == carnetId);
        if (carnet == null)
            return (null, new(404, "CARD_NOT_FOUND", "Carnet no encontrado."));

        var rechazo = await ValidaSocioAsync(carnet.SocioId);
        if (rechazo != null) return (null, rechazo);

        rechazo = carnet.Estatus switch
        {
            EstatusCarnet.Activo => null,
            EstatusCarnet.Bloqueado => new(403, "CARD_BLOCKED", "El carnet está bloqueado."),
            EstatusCarnet.Cancelado => new(403, "CARD_CANCELLED", "El carnet está cancelado."),
            EstatusCarnet.Expirado => new(403, "CARD_EXPIRED", "El carnet está vencido."),
            _ => new(403, "CARD_INVALID", "Estado de carnet inválido.")
        };
        if (rechazo != null) return (null, rechazo);

        if (!Enum.IsDefined(typeof(TipoCarnet), carnet.Tipo) || carnet.DiasValidez < 0)
            return (null, new(403, "CARD_INVALID", "Carnet inválido."));
        var hoy = (fechaLocal ?? CalendarioClub.Ahora).Date;
        if (carnet.Desde.Date > hoy)
            return (null, new(403, "CARD_NOT_YET_VALID", "El carnet aún no está vigente."));
        // Zero is the existing representation of a card without an expiry period.
        if (carnet.DiasValidez > 0 && (hoy - carnet.Desde.Date).TotalDays >= carnet.DiasValidez)
            return (null, new(403, "CARD_EXPIRED", "El carnet está vencido."));

        return (carnet, null);
    }

    public async Task<RechazoAcceso> ValidaSocioAsync(long socioId)
    {
        var socio = await _db.Socios.Where(x => x.Id == socioId)
            .Select(x => new { x.EstatusMembresia, x.NumeroCarnet }).SingleOrDefaultAsync();
        if (socio == null) return new(404, "MEMBER_NOT_FOUND", "Socio no encontrado.");
        var rechazo = socio.EstatusMembresia switch
        {
            EstatusMembresia.Bloqueada => new RechazoAcceso(403, "MEMBERSHIP_BLOCKED", "La membresía está bloqueada."),
            EstatusMembresia.Activa or EstatusMembresia.Pasiva or EstatusMembresia.NoResidente or EstatusMembresia.Cancelada => null,
            _ => new(403, "MEMBERSHIP_INVALID", "Estado de membresía inválido.")
        };
        if (rechazo != null) return rechazo;
        if (string.IsNullOrWhiteSpace(socio.NumeroCarnet))
            return new(503, "MEMBER_ACCOUNT_UNAVAILABLE", "No se pudo identificar la cuenta del socio para validar sus balances.");

        // This restriction is derived from current balances; never overwrite an administrative block.
        var pendientes = await _db.Cxc.Where(x => x.Cliente == socio.NumeroCarnet && x.Balance > 0)
            .Select(x => x.IdInterno).Distinct().Take(3).CountAsync();
        return pendientes >= 3
            ? new(403, "MEMBERSHIP_BALANCE_BLOCKED", "La membresía está bloqueada por tener al menos tres facturas con saldo pendiente.")
            : null;
    }

    public async Task<RechazoAcceso> ValidaManualAsync(string numeroIdentidad)
    {
        var identidad = IdentidadAcceso.Normalizar(numeroIdentidad);
        if (string.IsNullOrEmpty(identidad))
            return new(400, "IDENTITY_REQUIRED", "Debe indicar el documento de identidad.");

        // Compare legacy documents with the same normalization as the guest quota.
        // These values predate a persisted canonical identity and cannot be safely compared by raw text.
        IQueryable<string>[] fuentes =
        {
            _db.Carnets.Select(x => x.CarnetId),
            _db.Carnets.Select(x => x.NumeroIdentidad),
            _db.Socios.Select(x => x.NumeroCarnet),
            _db.Socios.Select(x => x.NumeroIdentidad),
            _db.Socios.SelectMany(x => x.Dependientes).Select(x => x.NumeroIdentidad),
            _db.Socios.SelectMany(x => x.Adicionales).Select(x => x.NumeroIdentidad),
            _db.Socios.SelectMany(x => x.Huespededes).Select(x => x.NumeroIdentidad),
            _db.InvitacionesDeSocio.Select(x => x.NumeroIdentidad)
        };
        foreach (var fuente in fuentes)
        {
            var documentos = await fuente.Where(x => x != null).ToListAsync();
            if (documentos.Any(x => IdentidadAcceso.Normalizar(x) == identidad))
                return new(409, "MANUAL_REQUIRES_CREDENTIAL", "Registre la entrada con el carnet o invitación para validar el acceso.");
        }
        return null;
    }
}
