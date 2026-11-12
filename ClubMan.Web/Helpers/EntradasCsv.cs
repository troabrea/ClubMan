using System.Globalization;
using System.Text;
using ClubMan.Shared.Dto;

namespace ClubMan.Web.Helpers;

public static class EntradasCsv
{
    private static readonly TimeZoneInfo Zona = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "SA Western Standard Time" : "America/Santo_Domingo");

    public static string Generar(IEnumerable<RegistroAccesoDto> entradas)
    {
        var csv = new StringBuilder("\uFEFF");
        csv.AppendLine("Registro,Fecha y hora (Santo Domingo),Tipo,Documento,Visitante,Socio titular,Carnet de referencia,Portero");
        foreach (var entrada in entradas)
        {
            var fecha = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(entrada.FechaHoraUtc, DateTimeKind.Utc), Zona);
            csv.AppendLine(string.Join(",", new[]
            {
                entrada.Id.ToString("D"),
                fecha.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                entrada.TipoPersona.ToString(),
                entrada.NumeroIdentidad,
                entrada.Nombre,
                entrada.NombreTitular,
                entrada.CarnetId,
                entrada.PorteroId.ToString("D")
            }.Select(Escapar)));
        }
        return csv.ToString();
    }

    private static string Escapar(string value)
    {
        value ??= string.Empty;
        var inicio = value.TrimStart();
        if ((inicio.Length > 0 && "=+-@".Contains(inicio[0])) ||
            (value.Length > 0 && value[0] is '\t' or '\r' or '\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
