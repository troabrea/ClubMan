using System.Net;
using ClubMan.Shared.Model;
using ClubMan.Shared.ViewModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClubMan.AppApi.Controllers;

[ApiController]
//[Authorize(Roles = "Admin")]
[AllowAnonymous]
[Route("api/[controller]")]
public class UsuarioAppController : ControllerBase
{
    private readonly HttpClient _http;
    private readonly ILogger<UsuarioAppController> _logger;

    public UsuarioAppController(IHttpClientFactory factory, ILogger<UsuarioAppController> logger)
    {
        _http = factory.CreateClient("WebApi");
        _logger = logger;
    }
    
    [HttpGet("ByCarnetId/{carnetId}", Name = "GetUsuarioAppByCarnet")]
    [Produces(typeof(UsuarioApp))]
    public async Task<IActionResult> GetUsuarioAppByCarnet(String carnetId)
    {
        var result = await _http.GetAsync($"api/UsuarioApp/ByCarnetId/{carnetId}");
        if (result.StatusCode == HttpStatusCode.NotFound)
        {
            return NotFound();
        }
        result.EnsureSuccessStatusCode();
        var usuario = await result.Content.ReadFromJsonAsync<UsuarioApp>();
        return usuario == null ? NotFound() : Ok(usuario);
    }
    
    [HttpPost("login", Name = "LoginAppUser")]
    [Produces(typeof(LoggedUserViewModel))]
    public async Task<IActionResult> LoginAppUser([FromBody] LoginViewModel loginViewModel)
    {
        var result = await _http.PostAsJsonAsync("api/UsuarioApp/login", loginViewModel);
        if (result.StatusCode == HttpStatusCode.NotFound) return NotFound();
        if (result.StatusCode == HttpStatusCode.BadRequest) return BadRequest();

        result.EnsureSuccessStatusCode();
        
        return  Ok( await result.Content.ReadFromJsonAsync<LoggedUserViewModel>() );
    }
    
    [HttpPost("activacarnet", Name = "ActivateCarnet")]
    [Produces(typeof(LoggedUserViewModel))]
    public async Task<IActionResult> ActivateCarnet([FromBody] UsuarioApp usuarioApp)
    {
        usuarioApp.Rol = "Socio";
        
        var result = await _http.PostAsJsonAsync("api/UsuarioApp", usuarioApp);
        if (result.StatusCode == HttpStatusCode.NotFound) return NotFound();
        if (result.StatusCode == HttpStatusCode.BadRequest) return BadRequest();

        result.EnsureSuccessStatusCode();
        
        return  Ok();
    }
    [HttpPost("actualizaperfil", Name = "UpdateProfile")]
    [Produces(typeof(LoggedUserViewModel))]
    public async Task<IActionResult> UpdateProfile([FromBody] UsuarioApp usuarioApp)
    {
        usuarioApp.Rol = "Socio";
        
        var result = await _http.PutAsJsonAsync("api/UsuarioApp", usuarioApp);
        if (result.StatusCode == HttpStatusCode.NotFound) return NotFound();
        if (result.StatusCode == HttpStatusCode.BadRequest) return BadRequest();

        result.EnsureSuccessStatusCode();
        
        return  Ok();
    }
}