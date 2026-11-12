using ClubMan.Shared.Model;

namespace ClubMan.Shared.Dto;

public record RegistroAccesoDto(Guid Id, DateTime FechaHoraUtc, long? SocioId, string CarnetId,
    TipoPersonaAcceso TipoPersona, long? ReferenciaPersonaId, string NumeroIdentidad, string Nombre,
    Guid PorteroId, Guid? InvitacionId, string NombreTitular);

public record PaginaAccesosDto(int Total, int Pagina, int Tamano, List<RegistroAccesoDto> Items);
