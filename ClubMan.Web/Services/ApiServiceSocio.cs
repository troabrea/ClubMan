using System.Text.Encodings.Web;
using ClubMan.Shared.Dto;
using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.Web.Components;

namespace ClubMan.Web.Services;



public partial class ApiService : IApiService
{
    public Task<List<Cobro>> GetCobros(string apiKey)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<Cobro>>("Cobro");
    }
    public async Task<List<CobroSync>> GetCobrosSync(string apiKey, CobroSyncReq req)
    {
        SetupClient(apiKey);
        var reqResult = await _httpClient.PostAsJsonAsync("CobroSync", req);
        reqResult.EnsureSuccessStatusCode();
        var result = await reqResult.Content.ReadFromJsonAsync<List<CobroSync>>();
        return result;
    }
    public Task<List<Socio>> GetSocios(string apiKey)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<Socio>>("Socio/all");
        
    }
    public Task<Socio> GetSocio(string apiKey, long socioId)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");
    }

    public async Task<Socio> UpdateSocioGenerales(string apiKey, Socio socio)
    {
        SetupClient(apiKey);
        var reqResult = await _httpClient.PostAsJsonAsync("Socio/generales", socio);
        reqResult.EnsureSuccessStatusCode();
        var result = await reqResult.Content.ReadFromJsonAsync<Socio>();
        return result;
    }

    public async Task<Socio> UpdateSocioMembresia(string apiKey, Socio socio, TipoSocio nuevoTipoSocio,
        string nuevoCarnet, EstatusMembresia nuevoEstatus, int nuevasAcciones)
    {
        SetupClient(apiKey);
        if(nuevoTipoSocio != socio.TipoSocio)
            socio.TipoSocio = nuevoTipoSocio;
        if(!string.IsNullOrEmpty(nuevoCarnet) && nuevoCarnet != socio.NumeroCarnet)
            socio.NumeroCarnet = nuevoCarnet;
        if(socio.EstatusMembresia != nuevoEstatus)
            socio.EstatusMembresia = nuevoEstatus;
        if (socio.CantidadAcciones != nuevasAcciones)
            socio.CantidadAcciones = nuevasAcciones;
        var reqResult = await _httpClient.PostAsJsonAsync("Socio/membresia", socio);
        reqResult.EnsureSuccessStatusCode();
        var result = await reqResult.Content.ReadFromJsonAsync<Socio>();
        return result;
    }

    public async Task<Socio> UpsertSocioAdicional(AppState appState, long socioId,  AdicionalSocio adicionalSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarAdicionalEvent( socioId,appState.UserName, adicionalSocio );
        await _httpClient.PostAsJsonAsync($"Socio/adicional/{socioId}", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> ReActivateSocioAdicional(AppState appState, long socioId,  AdicionalSocio adicionalSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarAdicionalEvent( socioId,appState.UserName, adicionalSocio );
        await _httpClient.PostAsJsonAsync($"Socio/adicional/activar", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> DeActivateSocioAdicional(AppState appState, long socioId,  AdicionalSocio adicionalSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarAdicionalEvent( socioId,appState.UserName, adicionalSocio );
        await _httpClient.PostAsJsonAsync($"Socio/adicional/cancelar", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> UpsertSocioDependiente(AppState appState, long socioId,  DependienteSocio dependienteSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarDependienteEvent( socioId,appState.UserName, dependienteSocio );
        await _httpClient.PostAsJsonAsync($"Socio/dependiente/{socioId}", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> DeActivateSocioDependiente(AppState appState, long socioId,  DependienteSocio dependienteSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarDependienteEvent( socioId,appState.UserName, dependienteSocio );
        await _httpClient.PostAsJsonAsync($"Socio/dependiente/cancelar", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> ReActivateSocioDependiente(AppState appState, long socioId,  DependienteSocio dependienteSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarDependienteEvent(socioId,appState.UserName, dependienteSocio );
        await _httpClient.PostAsJsonAsync($"Socio/dependiente/activar", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    
    public async Task<Socio> UpsertSocioHuesped(AppState appState, long socioId,  HuespedSocio huespedSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarHuespedEvent( socioId,appState.UserName, huespedSocio );
        await _httpClient.PostAsJsonAsync($"Socio/huesped/{socioId}", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> ReActivateSocioHuesped(AppState appState, long socioId,  HuespedSocio huespedSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarHuespedEvent(socioId,appState.UserName, huespedSocio );
        await _httpClient.PostAsJsonAsync($"Socio/huesped/activar", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    public async Task<Socio> DeActivateSocioHuesped(AppState appState, long socioId,  HuespedSocio huespedSocio)
    {
        SetupClient(appState.ClubKey);
        var agregarEvent = new AgregarHuespedEvent( socioId,appState.UserName, huespedSocio );
        await _httpClient.PostAsJsonAsync($"Socio/huesped/cancelar", agregarEvent);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");  
    }
    
    public async Task<Socio> DeleteAdicional(string apiKey, long socioId, long adicionalId)
    {
        SetupClient(apiKey);
        await _httpClient.DeleteAsync($"Socio/adicional/{socioId}/{adicionalId}");
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");
    }

    public async Task<Socio> UpsertEmbarcacion(string apiKey, long socioId, Embarcacion embarcacion)
    {
        SetupClient(apiKey);
        await _httpClient.PostAsJsonAsync($"Socio/embarcacion/{socioId}", embarcacion);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");
    }

    public async Task<Socio> DeleteEmbarcacion(string apiKey, long socioId, Embarcacion embarcacion)
    {
        SetupClient(apiKey);
        await _httpClient.PostAsJsonAsync($"Socio/embarcacion/remove/{socioId}", embarcacion);
        return await _httpClient.GetFromJsonAsync<Socio>($"Socio/{socioId}");
    }

    public Task<List<MovimientoSocio>> GetAprobacionesPendientes(string apiKey)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<MovimientoSocio>>("Movimientos");
    }

    public Task<List<MovimientoSocio>> GetAprobaciones(string apiKey)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<MovimientoSocio>>("Movimientos/aprobaciones");
    }

    public Task<List<MovimientoSocio>> GetRechazos(string apiKey)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<MovimientoSocio>>("Movimientos/rechazos");
    }

    public async Task ProcesaMovimento(string apiKey, ProcesaMovimientoEvent procesaEvent)
    {
        SetupClient(apiKey);
        var result = await _httpClient.PostAsJsonAsync($"Movimientos/procesar", procesaEvent);
        result.EnsureSuccessStatusCode();
    }

    public Task<List<FacturaDto>> GetEstadoDeCuenta(string apiKey, long socioId)
    {
        SetupClient(apiKey);
        return _httpClient.GetFromJsonAsync<List<FacturaDto>>($"Erp/EstadoDeCuenta/{socioId}");
    }
}