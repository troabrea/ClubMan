namespace ClubMan.Shared.Model;

public enum DestinoNotificacionEvento { Socio = 0, Eventos = 1 }
public enum EstadoNotificacionEvento { Pendiente = 0, EnProceso = 1, Enviada = 2, SinDestinatario = 3, Agotada = 4 }

public class NotificacionEvento
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long EventoId { get; set; }
    public long SocioId { get; set; }
    public Guid ReferenciaSolicitud { get; set; }
    public string HuellaSolicitud { get; set; }
    public DestinoNotificacionEvento Destino { get; set; }
    public string Destinatario { get; set; }
    public string Asunto { get; set; }
    public string Cuerpo { get; set; }
    public EstadoNotificacionEvento Estado { get; set; }
    public DateTime CreadaUtc { get; set; }
    public DateTime ProximoIntentoUtc { get; set; }
    public DateTime? ReservaHastaUtc { get; set; }
    public DateTime? EnviadaUtc { get; set; }
    public int Intentos { get; set; }
    public int Version { get; set; }
    public string UltimoError { get; set; }
}
