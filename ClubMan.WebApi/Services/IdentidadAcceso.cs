namespace ClubMan.WebApi.Services;

public static class IdentidadAcceso
{
    public static string Normalizar(string value) => string.IsNullOrWhiteSpace(value) ? null
        : new string(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
