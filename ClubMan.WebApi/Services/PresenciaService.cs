using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClubMan.WebApi.Services;

public class PresenciaOptions
{
    public bool ExigirAnfitrion { get; set; }
    public DateTime? DesdeUtc { get; set; }
    public int? VigenciaMinutos { get; set; }
}

public class PresenciaService
{
    private readonly ClubManContext _db;
    private readonly PresenciaOptions _options;
    public bool ExigirAnfitrion => _options.ExigirAnfitrion;

    public PresenciaService(ClubManContext db, IOptions<PresenciaOptions> options = null)
    {
        _db = db;
        _options = options?.Value ?? new();
    }

    public async Task<PresenciaDto> ConsultarAsync(long socioId, DateTime utc, CancellationToken ct = default)
    {
        if (!_options.DesdeUtc.HasValue || _options.DesdeUtc.Value.Kind != DateTimeKind.Utc ||
            _options.DesdeUtc > utc || _options.VigenciaMinutos is null or <= 0)
            return new(socioId, EstadoPresencia.Desconocida, null, null, "PRESENCE_NOT_CONFIGURED");

        var desde = _options.DesdeUtc.Value;
        var entrada = await _db.RegistrosAcceso.AsNoTracking()
            .Where(x => x.SocioId == socioId && x.TipoPersona == TipoPersonaAcceso.Socio &&
                x.Movimiento == MovimientoAcceso.Entrada && x.FechaHoraUtc >= desde && x.FechaHoraUtc <= utc)
            .OrderByDescending(x => x.FechaHoraUtc).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (entrada == null) return new(socioId, EstadoPresencia.Desconocida, null, null, "HOST_PRESENCE_UNKNOWN");
        if (await _db.RegistrosAcceso.CountAsync(x => x.SocioId == socioId && x.TipoPersona == TipoPersonaAcceso.Socio &&
                x.Movimiento == MovimientoAcceso.Entrada && x.FechaHoraUtc == entrada.FechaHoraUtc, ct) > 1)
            return new(socioId, EstadoPresencia.Desconocida, null, entrada.FechaHoraUtc, "HOST_PRESENCE_UNKNOWN");

        var cierre = await _db.RegistrosAcceso.AsNoTracking()
            .Where(x => x.EntradaId == entrada.Id && x.FechaHoraUtc <= utc)
            .OrderByDescending(x => x.FechaHoraUtc).ThenByDescending(x => x.Movimiento).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (cierre != null)
            return new(socioId, cierre.Movimiento == MovimientoAcceso.Salida ? EstadoPresencia.Fuera : EstadoPresencia.Desconocida,
                entrada.Id, cierre.FechaHoraUtc, cierre.Movimiento == MovimientoAcceso.Salida ? "HOST_NOT_PRESENT" : "HOST_PRESENCE_UNKNOWN");
        if ((utc - entrada.FechaHoraUtc).TotalMinutes >= _options.VigenciaMinutos.Value)
            return new(socioId, EstadoPresencia.Desconocida, entrada.Id, entrada.FechaHoraUtc, "HOST_PRESENCE_UNKNOWN");
        return new(socioId, EstadoPresencia.Dentro, entrada.Id, entrada.FechaHoraUtc, "HOST_PRESENT");
    }
}
