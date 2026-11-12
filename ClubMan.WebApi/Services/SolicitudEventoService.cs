using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClubMan.WebApi.Services;

public record ResultadoSolicitudEvento(long EventoId, string CodigoError = null, string MensajeError = null, int StatusCode = 400);

public class SolicitudEventoService
{
    private readonly ClubManContext _db;
    private readonly EmailSettings _email;

    public SolicitudEventoService(ClubManContext db, IOptions<EmailSettings> email)
    {
        _db = db;
        _email = email.Value;
    }

    public async Task<ResultadoSolicitudEvento> CrearAsync(EventoDeSocio evento, CancellationToken ct = default)
    {
        if (evento == null || evento.MovimientoId == Guid.Empty)
            return new(0, "REQUEST_REFERENCE_REQUIRED", "La solicitud requiere una referencia estable.");
        var referencia = evento.MovimientoId;
        var huella = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        { evento.SocioId, evento.InstalacionId, evento.FechaHora, evento.Horas, evento.Descripcion, evento.Personas, evento.Invitados }))));
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await BloqueoTransaccional.TomarAsync(_db, $"ClubMan:SolicitudEvento:{evento.SocioId}:{referencia:D}", ct))
                return new(0, "REQUEST_BUSY", "La solicitud está siendo procesada.", 503);
            var previa = await _db.NotificacionesEvento.AsNoTracking()
                .FirstOrDefaultAsync(x => x.SocioId == evento.SocioId && x.ReferenciaSolicitud == referencia, ct);
            if (previa != null)
                return previa.HuellaSolicitud == huella
                    ? new(previa.EventoId)
                    : new(0, "REQUEST_REFERENCE_CONFLICT", "La referencia ya se usó para otra solicitud.", 409);
            var socio = await _db.Socios.FindAsync(new object[] { evento.SocioId }, ct);
            if (socio == null) return new(0, "MEMBER_NOT_FOUND", "Socio no encontrado.", 404);
            var instalacion = await _db.Instalaciones.FindAsync(new object[] { evento.InstalacionId }, ct);
            if (instalacion == null) return new(0, "FACILITY_NOT_FOUND", "Instalación no encontrada.", 404);
            evento.Id = 0;
            evento.NotificadoEmail = false;
            evento.Costo = instalacion.CostoReserva;
            _db.Add(evento);
            await _db.SaveChangesAsync(ct);
            var cuerpo = new StringBuilder()
                .AppendLine($"Solicitud de reserva recibida #{evento.Id}")
                .AppendLine("Esta notificación confirma recepción; no constituye aprobación.")
                .AppendLine($"Socio: {socio.Nombre}")
                .AppendLine($"Carnet: {socio.NumeroCarnet}")
                .AppendLine($"Descripción: {evento.Descripcion}")
                .AppendLine($"Fecha solicitada: {evento.FechaHora:dd/MM/yyyy HH:mm}")
                .AppendLine($"Lugar: {instalacion.Descripcion}")
                .AppendLine($"Personas: {evento.Personas}");
            foreach (var invitado in evento.Invitados ?? new())
                cuerpo.AppendLine($"Invitado: {invitado.Nombre} - {invitado.NumeroIdentidad}");
            var ahora = DateTime.UtcNow;
            foreach (var destino in new[] { DestinoNotificacionEvento.Socio, DestinoNotificacionEvento.Eventos })
            {
                var raw = destino == DestinoNotificacionEvento.Socio ? socio.Email : _email.EventsRecipient;
                var valido = !string.IsNullOrWhiteSpace(raw) && MailAddress.TryCreate(raw.Trim(), out _);
                var destinatario = valido ? new MailAddress(raw.Trim()).Address : null;
                _db.Add(new NotificacionEvento
                {
                    EventoId = evento.Id, SocioId = socio.Id, ReferenciaSolicitud = referencia, HuellaSolicitud = huella,
                    Destino = destino, Destinatario = destinatario, Cuerpo = cuerpo.ToString(),
                    Asunto = $"Solicitud de reserva recibida #{evento.Id} - Club Náutico",
                    CreadaUtc = ahora, ProximoIntentoUtc = ahora,
                    Estado = valido ? EstadoNotificacionEvento.Pendiente : EstadoNotificacionEvento.SinDestinatario,
                    UltimoError = valido ? null : "DESTINATARIO_AUSENTE_O_INVALIDO"
                });
            }
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new(evento.Id);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _db.ChangeTracker.Clear();
            throw;
        }
    }
}
