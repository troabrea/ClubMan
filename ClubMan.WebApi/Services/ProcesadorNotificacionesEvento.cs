using System.Net.Mail;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Services;

public class ProcesadorNotificacionesEvento
{
    private readonly ClubManContext _db;
    private readonly IMyEmailService _email;
    private readonly ILogger<ProcesadorNotificacionesEvento> _logger;
    private readonly Func<DateTime> _utcNow;
    private const int MaxIntentos = 5;

    public ProcesadorNotificacionesEvento(ClubManContext db, IMyEmailService email,
        ILogger<ProcesadorNotificacionesEvento> logger, Func<DateTime> utcNow = null)
    {
        _db = db;
        _email = email;
        _logger = logger;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task ProcesarPendientesAsync(CancellationToken ct = default)
    {
        await ConciliarConfirmacionesAsync(ct);
        if (string.IsNullOrWhiteSpace(_email.EmailSettings.Host)) return;
        if (!MailAddress.TryCreate(_email.EmailSettings.From, out _) || _email.EmailSettings.Port is < 1 or > 65535)
        {
            _logger.LogWarning("Configuración SMTP incompleta; los pendientes de eventos se conservan sin consumir intentos.");
            return;
        }
        for (var i = 0; i < 50; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ahora = _utcNow();
            var pendiente = await _db.NotificacionesEvento
                .Where(x => x.Estado == EstadoNotificacionEvento.Pendiente && x.ProximoIntentoUtc <= ahora ||
                    x.Estado == EstadoNotificacionEvento.EnProceso && x.ReservaHastaUtc <= ahora)
                .OrderBy(x => x.CreadaUtc).ThenBy(x => x.Id).FirstOrDefaultAsync(ct);
            if (pendiente == null) break;
            if (pendiente.Intentos >= MaxIntentos)
            {
                pendiente.Estado = EstadoNotificacionEvento.Agotada;
                pendiente.Version++;
            }
            else
            {
                pendiente.Estado = EstadoNotificacionEvento.EnProceso;
                pendiente.ReservaHastaUtc = ahora.AddMinutes(10);
                pendiente.Intentos++;
                pendiente.Version++;
            }
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { _db.ChangeTracker.Clear(); continue; }
            if (pendiente.Estado == EstadoNotificacionEvento.Agotada) continue;
            try
            {
                await _email.SendEmailAsync(pendiente.Asunto, pendiente.Cuerpo, pendiente.Destinatario, ct);
                pendiente.Estado = EstadoNotificacionEvento.Enviada;
                pendiente.EnviadaUtc = _utcNow();
                pendiente.UltimoError = null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                pendiente.Estado = pendiente.Intentos >= MaxIntentos ? EstadoNotificacionEvento.Agotada : EstadoNotificacionEvento.Pendiente;
                pendiente.ProximoIntentoUtc = _utcNow().AddMinutes(5);
                pendiente.UltimoError = error.GetType().Name;
                _logger.LogWarning("Fallo de notificación {Id}; intento {Intento}; error {Error}",
                    pendiente.Id, pendiente.Intentos, pendiente.UltimoError);
            }
            pendiente.ReservaHastaUtc = null;
            pendiente.Version++;
            // A persistence failure stops the batch. Its lease remains durable for recovery.
            await _db.SaveChangesAsync(ct);
        }
        await ConciliarConfirmacionesAsync(ct);
    }

    private async Task ConciliarConfirmacionesAsync(CancellationToken ct)
    {
        var confirmados = await _db.EventosDeSocio.Where(e => !e.NotificadoEmail &&
                _db.NotificacionesEvento.Count(n => n.EventoId == e.Id) == 2 &&
                !_db.NotificacionesEvento.Any(n => n.EventoId == e.Id && n.Estado != EstadoNotificacionEvento.Enviada))
            .Take(50).ToListAsync(ct);
        foreach (var evento in confirmados) evento.NotificadoEmail = true;
        if (confirmados.Count > 0) await _db.SaveChangesAsync(ct);
    }
}
