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

    public Task<VisitasSocio> GetVisitasDeSocio(string apiKey, long socioId)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<VisitasSocio>($"Visitas/socio/{socioId}");
    }
    
    
}