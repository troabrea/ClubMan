using ClubMan.Shared.Model;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    [Fact]
    public async Task Third_guest_entry_is_rejected_across_hosts()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var first = await Invitation();
        var second = await Invitation();
        _db.Add(new Socio { Id = 2, SocioId = "TEST-2", NumeroCarnet = "TEST-2" });
        _db.Add(new Carnet { CarnetId = "TEST-2", SocioId = 2, Desde = DateTime.Today.AddDays(-1) });
        var third = new InvitacionDeSocio { SocioId = 2, NumeroCarnet = "TEST-2", NumeroIdentidad = "GUEST-TEST" };
        _db.Add(third);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        await RecordHostEntry();
        await RecordHostEntry(carnetId: "TEST-2");
        Assert.Equal(200, Status(await WebController().PostVisitaInvitadoSocio(first.Id, PorteroId)));
        Assert.Equal(200, Status(await WebController().PostVisitaInvitadoSocio(second.Id, PorteroId)));
        Rejected(await WebController().PostVisitaInvitadoSocio(third.Id, PorteroId), 403, "GUEST_MONTHLY_LIMIT_REACHED");
        Assert.Equal(4, (await _db.Visitas.SingleAsync()).Cantidad);
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(third.Id)).Estatus);
    }

    [Fact]
    public async Task Same_operation_key_does_not_count_member_twice()
    {
        await UpdateMember(EstatusMembresia.Activa);
        _accessor.HttpContext.Request.Headers["Idempotency-Key"] = "test-operation";
        Assert.Equal(200, Status(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
        Assert.Equal(200, Status(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
        Assert.Equal(1, (await _db.Visitas.SingleAsync()).Cantidad);
        Assert.Equal(1, (await _db.VisitasSocio.SingleAsync()).Cantidad);
    }
}
