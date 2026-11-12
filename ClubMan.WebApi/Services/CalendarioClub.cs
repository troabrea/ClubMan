namespace ClubMan.WebApi.Services;

public static class CalendarioClub
{
    private static readonly TimeZoneInfo Zona = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "SA Western Standard Time" : "America/Santo_Domingo");
    public static DateTime Ahora => DesdeUtc(DateTime.UtcNow);
    public static DateTime DesdeUtc(DateTime fechaUtc) => TimeZoneInfo.ConvertTimeFromUtc(fechaUtc, Zona);
    public static DateTime InicioDiaUtc(DateTime fechaUtc) => TimeZoneInfo.ConvertTimeToUtc(DesdeUtc(fechaUtc).Date, Zona);
}
