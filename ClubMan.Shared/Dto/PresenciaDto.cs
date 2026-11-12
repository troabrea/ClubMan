namespace ClubMan.Shared.Dto;

public enum EstadoPresencia { Desconocida, Dentro, Fuera }
public record PresenciaDto(long SocioId, EstadoPresencia Estado, Guid? EntradaId,
    DateTime? ActualizadoUtc, string Codigo);
public record CorregirPresenciaDto(string Motivo);
