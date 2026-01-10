using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Controllers;

[ApiController]
//[Authorize(Roles = "User")]
[AllowAnonymous]
[Route("api/[controller]")]
public class AdminController : ControllerBase
{
    private readonly ClubManContext _db;
    private readonly ILogger<AdminController> _logger;
    // private readonly Guid _empresaKey;
    public AdminController(ClubManContext db, ILogger<AdminController> logger)
    {
        _db = db;
        _logger = logger;
    }
    
    [HttpGet("Preferencias", Name = "GetPreferencias")]
    [Produces(typeof(Empresa))]
    public async Task<IActionResult> GetPreferencias()
    {
        
        var result = await _db.Empresas.FirstOrDefaultAsync();
        return result == null ? NotFound() : Ok(result);
    }
    
    [HttpPost("Preferencias",Name = "UpdatePreferencias")]
    public async Task<IActionResult> Post([FromBody] Empresa empresa)
    {
        // if (empresa.Id != _empresaKey)
        // {
        //     return Unauthorized();
        // }
        
        
        var dbEmpresa = await _db.Empresas.FirstOrDefaultAsync(x => x.Id == empresa.Id);
        if(dbEmpresa == null) return NotFound();
        dbEmpresa.Nombre = empresa.Nombre;
        dbEmpresa.LogoUrl = empresa.LogoUrl;
        dbEmpresa.Mision = empresa.Mision;
        dbEmpresa.Vision = empresa.Vision;
        dbEmpresa.Telefono = empresa.Telefono;
        dbEmpresa.Email = empresa.Email;
        dbEmpresa.Direccion = empresa.Direccion;
        dbEmpresa.Instagram = empresa.Instagram;
        dbEmpresa.Facebook = empresa.Facebook;
        dbEmpresa.PrimaryColor = empresa.PrimaryColor;
        dbEmpresa.SecondaryColor = empresa.SecondaryColor;
        dbEmpresa.SobreNosotros = empresa.SobreNosotros;
        dbEmpresa.WhatsApp = empresa.WhatsApp;
        dbEmpresa.TelefonoAdicional = empresa.TelefonoAdicional;
        dbEmpresa.Youtube = empresa.Youtube;
        
        await _db.SaveChangesAsync();
        
        // var entry = _db.Entry(empresa);
        // if (entry.State == EntityState.Detached)
        // {
        //     entry.State = EntityState.Modified;
        //     await _db.SaveChangesAsync();
        // }
        
        return Ok();
    }
    
    [HttpGet("Usuarios", Name = "GetUsuariosEmpresa")]
    public async Task<IActionResult> GetUsuarios()
    {
        var result = await _db.Usuarios.ToListAsync();
        return Ok(result);
    }
    
    [HttpPost("Usuarios",Name = "UpdateUsuarioEmpresa")]
    public async Task<IActionResult> PostUsuario([FromBody] Usuario usuario)
    {
        var entry = _db.Entry(usuario);
        if (entry.State != EntityState.Detached)
        {
            entry.State = EntityState.Modified;
            await _db.SaveChangesAsync();
        }
        return Ok();
    }
    
    
    [HttpGet("Politicas", Name = "GetPoliticasEmpresa")]
    public async Task<IActionResult> GetPoliticas()
    {
        var result = await _db.Politicas.FirstOrDefaultAsync();
        if (result == null)
        {
            result = new Politica();
            _db.Add(result);
            await _db.SaveChangesAsync();
        }
        return Ok(result);
    }
    
    [HttpPost("Politicas",Name = "UpdatePolicitasEmpresa")]
    public async Task<IActionResult> PostUsuario([FromBody] Politica politica)
    {
        var dbPolitica = await _db.Politicas.FirstOrDefaultAsync(x => x.Id == politica.Id);
        if(dbPolitica == null) return NotFound();
        dbPolitica.AntiguedadParaHonorifico = politica.AntiguedadParaHonorifico;
        dbPolitica.AntiguedadParaHonorificoPropietario = politica.AntiguedadParaHonorificoPropietario;
        dbPolitica.CuotasParaPasividad = politica.CuotasParaPasividad;
        dbPolitica.DiasMembresiaHuesped = politica.DiasMembresiaHuesped;
        dbPolitica.EdadParaHonorifico = politica.EdadParaHonorifico;
        dbPolitica.EdadParaHonorificoPropietario = politica.EdadParaHonorificoPropietario;
        dbPolitica.EntradasNoResidentes = politica.EntradasNoResidentes;
        dbPolitica.InvitadosPorDia = politica.InvitadosPorDia;
        dbPolitica.LimiteHuespedes = politica.LimiteHuespedes;
        dbPolitica.MenoriaDeEdad = politica.MenoriaDeEdad;
        dbPolitica.VisitasAlMesInvitados = politica.VisitasAlMesInvitados;
        await _db.SaveChangesAsync();
        
        return Ok();
    }
}