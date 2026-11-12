using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Services;

public class PresenciaService
{
    private readonly ClubManContext _db;

    public PresenciaService(ClubManContext db)
    {
        _db = db;
    }

    public async Task<PresenciaDto> ConsultarAsync(long socioId, DateTime utc, CancellationToken ct = default)
    {
        var desde = CalendarioClub.InicioDiaUtc(utc);
        var entrada = await _db.RegistrosAcceso.AsNoTracking()
            .Where(x => x.SocioId == socioId && x.TipoPersona == TipoPersonaAcceso.Socio &&
                x.Movimiento == MovimientoAcceso.Entrada && x.FechaHoraUtc >= desde && x.FechaHoraUtc <= utc)
            .OrderByDescending(x => x.FechaHoraUtc).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return entrada == null
            ? new(socioId, EstadoPresencia.Fuera, null, null, "HOST_ENTRY_REQUIRED")
            : new(socioId, EstadoPresencia.Dentro, entrada.Id, entrada.FechaHoraUtc, "HOST_ENTERED_TODAY");
    }
}
