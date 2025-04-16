using ClubMan.Shared.Dto;
using ClubMan.WebApi.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClubMan.WebApi.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
public class CobroSyncController : TenantController
{
    private readonly ClubManContext _db;
    private readonly ILogger<CobroSyncController> _logger;

    public CobroSyncController(ClubManContext db, ILogger<CobroSyncController> logger,
        IHttpContextAccessor httpContextAccessor) : base(httpContextAccessor)
    {
        _db = db;
        _logger = logger;
    }
    
    [HttpPost(Name = "GetCobrosSyncInfo")]
    public async Task<IActionResult> GetCobrosSyncInfo([FromBody] CobroSyncReq req)
    {
        var query = _db.CobrosSync.OrderByDescending( x => x.Fecha).Where(x => x.Fecha >= req.From.Date && x.Fecha < req.To.AddDays(1).Date);
        if (!string.IsNullOrEmpty(req.Fuente))
        {
            query = query.Where(x => x.Fuente == req.Fuente);
        }
        if (!string.IsNullOrEmpty(req.Carnet))
        {
            query = query.Where(x => x.Carnet == req.Carnet);
        }
        return Ok(query);
    }
    
}