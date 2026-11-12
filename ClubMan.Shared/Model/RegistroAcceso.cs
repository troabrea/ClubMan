namespace ClubMan.Shared.Model;

public enum TipoPersonaAcceso { Socio, Dependiente, Huesped, Adicional, Invitado, Manual }

public class RegistroAcceso
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime FechaHoraUtc { get; set; }
    public string Periodo { get; set; }
    public long? SocioId { get; set; }
    public string CarnetId { get; set; }
    public TipoPersonaAcceso TipoPersona { get; set; }
    public long? ReferenciaPersonaId { get; set; }
    public string NumeroIdentidad { get; set; }
    public string Nombre { get; set; }
    public Guid PorteroId { get; set; }
    public Guid? InvitacionId { get; set; }
    public string VisitaManualId { get; set; }
    public string ClaveOperacion { get; set; }
    public string HuellaOperacion { get; set; }
}
