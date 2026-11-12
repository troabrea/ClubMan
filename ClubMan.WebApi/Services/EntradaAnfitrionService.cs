using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Services;

public class EntradaAnfitrionService
{
    private readonly ClubManContext _db;

    public EntradaAnfitrionService(ClubManContext db)
    {
        _db = db;
    }

    public Task<bool> TieneEntradaPreviaAsync(long socioId, DateTime utc, CancellationToken ct = default)
    {
        var desde = CalendarioClub.InicioDiaUtc(utc);
        return _db.RegistrosAcceso.AsNoTracking().AnyAsync(x => x.SocioId == socioId &&
            x.TipoPersona == TipoPersonaAcceso.Socio && x.FechaHoraUtc >= desde && x.FechaHoraUtc <= utc, ct);
    }
}
