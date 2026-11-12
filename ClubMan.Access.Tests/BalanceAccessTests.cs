using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    private async Task ThreePendingInvoices()
    {
        await BalanceTestData.AddAsync(_db, "invoice-1", type: "Membresía");
        await BalanceTestData.AddAsync(_db, "invoice-2", type: "Consumo");
        await BalanceTestData.AddAsync(_db, "invoice-3", type: "Reserva");
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(1, 200)]
    [InlineData(2, 200)]
    [InlineData(3, 403)]
    [InlineData(4, 403)]
    public async Task Balance_threshold_counts_invoices_without_waiting_for_due_date_or_fourth_invoice(int invoices, int expected)
    {
        await UpdateMember(EstatusMembresia.Activa);
        for (var i = 0; i < invoices; i++)
            await BalanceTestData.AddAsync(_db, $"invoice-{i}", type: $"type-{i}");
        var result = await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId);
        Assert.Equal(expected, Status(result));
        if (expected == 403)
        {
            Rejected(result, 403, "MEMBERSHIP_BALANCE_BLOCKED");
            await NoVisits();
        }
        else Assert.Single(await _db.RegistrosAcceso.ToListAsync());
    }

    [Fact]
    public async Task Paid_credit_duplicate_and_other_clients_invoices_do_not_inflate_the_count()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await BalanceTestData.AddAsync(_db, "one");
        await BalanceTestData.AddAsync(_db, "one");
        await BalanceTestData.AddAsync(_db, "two");
        await BalanceTestData.AddAsync(_db, "paid", 0);
        await BalanceTestData.AddAsync(_db, "credit", -100);
        await BalanceTestData.AddAsync(_db, "another-client", client: "TEST-10");
        Assert.Equal(200, Status(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
        await BalanceTestData.AddAsync(_db, "three", 0.01m);
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, "MEMBERSHIP_BALANCE_BLOCKED");
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
    }

    [Theory]
    [InlineData(EstatusMembresia.Activa)]
    [InlineData(EstatusMembresia.Pasiva)]
    [InlineData(EstatusMembresia.NoResidente)]
    [InlineData(EstatusMembresia.Cancelada)]
    public async Task Partial_payment_keeps_restriction_but_settlement_restores_access_without_changing_membership(EstatusMembresia status)
    {
        await UpdateMember(status);
        await ThreePendingInvoices();
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, "MEMBERSHIP_BALANCE_BLOCKED");
        await BalanceTestData.PayAsync(_db, "invoice-1", 0.01m);
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, "MEMBERSHIP_BALANCE_BLOCKED");
        await NoVisits();
        await BalanceTestData.PayAsync(_db, "invoice-1", 0);
        using var restarted = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        Assert.Equal(200, Status(await WebAt(NovemberUtc, restarted).PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
        Assert.Equal(status, (await _db.Socios.AsNoTracking().SingleAsync()).EstatusMembresia);
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
    }

    [Fact]
    public async Task Settling_balance_never_removes_an_administrative_block()
    {
        await ThreePendingInvoices();
        await BalanceTestData.PayAsync(_db, "invoice-1", 0);
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, "MEMBERSHIP_BLOCKED");
        Assert.Equal(EstatusMembresia.Bloqueada, (await _db.Socios.SingleAsync()).EstatusMembresia);
        await NoVisits();
    }

    [Fact]
    public async Task Settling_balance_does_not_remove_a_card_block()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Estatus = EstatusCarnet.Bloqueado);
        await ThreePendingInvoices();
        await BalanceTestData.PayAsync(_db, "invoice-1", 0);
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, "CARD_BLOCKED");
        await NoVisits();
    }

    [Fact]
    public async Task Balance_restriction_applies_to_dependents_additionals_and_hosted_guests()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Tipo = TipoCarnet.Dependiente);
        await AddAdditional();
        var invitation = await Invitation();
        await ThreePendingInvoices();
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, "MEMBERSHIP_BALANCE_BLOCKED");
        Rejected(await WebController().PostVisitaAdicionalSocio(new VisitaAdicionalSocioRegistradaEvent
            { CarnetId = "TEST-1", NumeroIndentidad = "ADDITIONAL-TEST" }, PorteroId), 403, "MEMBERSHIP_BALANCE_BLOCKED");
        Rejected(await WebController().PostVisitaInvitadoSocio(invitation.Id, PorteroId), 403, "MEMBERSHIP_BALANCE_BLOCKED");
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.SingleAsync()).Estatus);
        await NoVisits();
    }

    [Fact]
    public async Task Host_with_three_pending_invoices_cannot_create_an_invitation()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await ThreePendingInvoices();
        var controller = new ClubMan.WebApi.Controllers.AppEventsController(_db,
            NullLogger<ClubMan.WebApi.Controllers.AppEventsController>.Instance, _accessor, new AccesoService(_db),
            new RegistroAccesoService(_db, new AccesoService(_db)))
            { ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = _accessor.HttpContext } };
        var result = await controller.AddInvitationRequest(new SolicitarInvitadoEvent(Guid.NewGuid(), "TEST-1",
            CalendarioClub.Ahora, "GUEST-TEST", "Prueba", "", ""));
        Rejected(result.Result, 403, "MEMBERSHIP_BALANCE_BLOCKED");
        Assert.Empty(await _db.InvitacionesDeSocio.ToListAsync());
    }

    [Fact]
    public async Task Missing_account_link_does_not_treat_member_as_debt_free()
    {
        await UpdateMember(EstatusMembresia.Activa);
        (await _db.Socios.FindAsync(1L)).NumeroCarnet = " ";
        await _db.SaveChangesAsync();
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 503, "MEMBER_ACCOUNT_UNAVAILABLE");
        await NoVisits();
    }

    [Fact]
    public async Task Unavailable_balance_source_never_records_an_admission()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await _db.Database.ExecuteSqlRawAsync("DROP VIEW [Balances]");
        await Assert.ThrowsAsync<SqliteException>(() => WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId));
        await NoVisits();
    }
}
