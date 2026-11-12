using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;

namespace ClubMan.Web.Services;

public partial class ApiService : IApiService
{
    public Task<List<Visitas>> GetResumenVisitas(string apiKey)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<Visitas>>($"Visitas");
    }

    public Task<List<Visitas>> GetVisitas(string apiKey, DateTime from, DateTime to)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<Visitas>>($"Visitas/rango?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
    }

    public Task<VisitaReportDto> GetVisitasReport(string apiKey, int year, int month)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<VisitaReportDto>($"Visitas/rango/{year}/{month}");
    }

    public async Task<List<RegistroAccesoDto>> GetDetalleAccesos(string apiKey, int year, int month)
    {
        SetupClient(apiKey);
        var entradas = new List<RegistroAccesoDto>();
        var ids = new HashSet<Guid>();
        int? total = null;
        var pagina = 1;
        do
        {
            var respuesta = await _httpClient.GetFromJsonAsync<PaginaAccesosDto>(
                $"Visitas/detalle/{year}/{month}?pagina={pagina}&tamano=200");
            if (respuesta?.Items == null)
                throw new InvalidOperationException("No se recibió el detalle de entradas.");
            total ??= respuesta.Total;
            if (respuesta.Total != total.Value || (respuesta.Items.Count == 0 && entradas.Count < total.Value))
                throw new InvalidOperationException("El detalle de entradas cambió o está incompleto. Reintente la descarga.");
            foreach (var entrada in respuesta.Items)
            {
                if (!ids.Add(entrada.Id))
                    throw new InvalidOperationException("El detalle de entradas cambió durante la descarga. Reintente.");
                entradas.Add(entrada);
            }
            if (entradas.Count > total.Value)
                throw new InvalidOperationException("El detalle de entradas cambió durante la descarga. Reintente.");
            pagina++;
        } while (entradas.Count < total.Value);
        return entradas;
    }

    public Task<VisitasSocio> GetVisitasDeSocio(string apiKey, long socioId)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<VisitasSocio>($"Visitas/socio/{socioId}");
    }
    
    
}