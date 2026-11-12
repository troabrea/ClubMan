using ClubMan.Shared.Dto;
using ClubMan.Shared.Events;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using WebVisitas = ClubMan.WebApi.Controllers.VisitasController;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    private WebVisitas WebController() => new(_db, NullLogger<WebVisitas>.Instance, _accessor, new RegistroAccesoService(_db, new AccesoService(_db)))
    { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };

    private async Task UpdateMember(EstatusMembresia status)
    {
        (await _db.Socios.FindAsync(1L)).EstatusMembresia = status;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task UpdateCard(Action<Carnet> update)
    {
        update(await _db.Carnets.FindAsync("TEST-1"));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task NoVisits()
    {
        Assert.Empty(await _db.VisitasSocio.ToListAsync());
        Assert.Empty(await _db.Visitas.ToListAsync());
        Assert.Empty(await _db.VisitasInvitado.ToListAsync());
        Assert.Empty(await _db.VisitasManuales.ToListAsync());
        Assert.Empty(await _db.RegistrosAcceso.ToListAsync());
    }

    private void Rejected(IActionResult result, int status, string code)
    {
        Assert.Equal(status, Status(result));
        var error = Assert.IsType<AccessErrorDto>(Assert.IsType<ObjectResult>(result).Value);
        Assert.Equal(code, error.Code);
        Assert.Equal(_accessor.HttpContext.TraceIdentifier, error.TraceId);
        Assert.False(string.IsNullOrWhiteSpace(error.TraceId));
    }

    [Theory]
    [InlineData(EstatusMembresia.Bloqueada, TipoCarnet.Principal)]
    [InlineData(EstatusMembresia.Bloqueada, TipoCarnet.Dependiente)]
    [InlineData(EstatusMembresia.Bloqueada, TipoCarnet.Huesped)]
    [InlineData(EstatusMembresia.Bloqueada, TipoCarnet.Adicional)]
    public async Task Member_restriction_applies_to_every_card_type(EstatusMembresia status, TipoCarnet type)
    {
        await UpdateMember(status);
        await UpdateCard(c => c.Tipo = type);
        var result = await WebController().PostVisitaSocio(new Carnet
        { CarnetId = "TEST-1", SocioId = 999, Tipo = TipoCarnet.Principal, Estatus = EstatusCarnet.Activo }, PorteroId);
        Rejected(result, 403, status == EstatusMembresia.Bloqueada ? "MEMBERSHIP_BLOCKED" : "MEMBERSHIP_CANCELLED");
        await NoVisits();
    }

    [Theory]
    [InlineData(TipoCarnet.Principal)]
    [InlineData(TipoCarnet.Dependiente)]
    [InlineData(TipoCarnet.Huesped)]
    [InlineData(TipoCarnet.Adicional)]
    public async Task Admission_uses_persisted_member_and_card_type(TipoCarnet type)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Tipo = type);
        var result = await WebController().PostVisitaSocio(new Carnet
        { CarnetId = "TEST-1", SocioId = 999, Tipo = TipoCarnet.Principal, Estatus = EstatusCarnet.Bloqueado }, PorteroId);
        Assert.Equal(200, Status(result));
        var visit = Assert.Single(await _db.VisitasSocio.ToListAsync());
        Assert.Equal(1L, visit.SocioId);
        Assert.Equal(1, visit.Cantidad);
        Assert.Equal(type == TipoCarnet.Principal ? 1 : 0, visit.CantidadPrincipal);
        Assert.Equal(type == TipoCarnet.Dependiente ? 1 : 0, visit.CantidadDependientes);
        Assert.Equal(type == TipoCarnet.Huesped ? 1 : 0, visit.CantidadHuespedes);
        Assert.Equal(type == TipoCarnet.Adicional ? 1 : 0, visit.CantidadAdicionales);
    }

    [Theory]
    [InlineData(EstatusMembresia.Pasiva)]
    [InlineData(EstatusMembresia.NoResidente)]
    [InlineData(EstatusMembresia.Cancelada)]
    public async Task Membership_status_other_than_blocked_does_not_restrict_admission(EstatusMembresia status)
    {
        await UpdateMember(status);
        Assert.Equal(200, Status(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
    }

    [Theory]
    [InlineData(EstatusCarnet.Bloqueado, "CARD_BLOCKED")]
    [InlineData(EstatusCarnet.Cancelado, "CARD_CANCELLED")]
    [InlineData(EstatusCarnet.Expirado, "CARD_EXPIRED")]
    [InlineData((EstatusCarnet)999, "CARD_INVALID")]
    public async Task Card_restriction_overrides_client_copy(EstatusCarnet status, string code)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Estatus = status);
        Rejected(await WebController().PostVisitaSocio(new Carnet
        { CarnetId = "TEST-1", Estatus = EstatusCarnet.Activo }, PorteroId), 403, code);
        await NoVisits();
    }

    [Theory]
    [InlineData(-10, 10, "CARD_EXPIRED")]
    [InlineData(1, 0, "CARD_NOT_YET_VALID")]
    [InlineData(-10, -1, "CARD_INVALID")]
    public async Task Card_dates_are_checked_before_recording(int startOffset, int days, string code)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => { c.Desde = CalendarioClub.Ahora.Date.AddDays(startOffset); c.DiasValidez = days; });
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId), 403, code);
        await NoVisits();
    }

    [Fact]
    public async Task Card_is_valid_during_its_last_day()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => { c.Desde = CalendarioClub.Ahora.Date.AddDays(-9); c.DiasValidez = 10; });
        Assert.Equal(200, Status(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
    }

    [Fact]
    public async Task Unknown_card_does_not_create_visit_for_submitted_member()
    {
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "unknown", SocioId = 1 }, PorteroId),
            404, "CARD_NOT_FOUND");
        await NoVisits();
    }

    private async Task<InvitacionDeSocio> Invitation()
    {
        var invitation = new InvitacionDeSocio { SocioId = 1, NumeroCarnet = "TEST-1", NumeroIdentidad = "GUEST-TEST" };
        _db.Add(invitation);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return invitation;
    }

    [Theory]
    [InlineData(EstatusMembresia.Bloqueada, "MEMBERSHIP_BLOCKED")]
    public async Task Restricted_host_cannot_admit_guest(EstatusMembresia status, string code)
    {
        await UpdateMember(status);
        var invitation = await Invitation();
        Rejected(await WebController().PostVisitaInvitadoSocio(invitation.Id, PorteroId), 403, code);
        await NoVisits();
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
    }

    [Fact]
    public async Task Blocked_host_card_does_not_consume_invitation()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Estatus = EstatusCarnet.Bloqueado);
        var invitation = await Invitation();
        Rejected(await WebController().PostVisitaInvitadoSocio(invitation.Id, PorteroId), 403, "CARD_BLOCKED");
        await NoVisits();
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
    }

    [Fact]
    public async Task Valid_guest_is_recorded_and_invitation_is_consumed()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry();
        var invitation = await Invitation();
        Assert.Equal(200, Status(await WebController().PostVisitaInvitadoSocio(invitation.Id, PorteroId)));
        Assert.Single(await _db.VisitasInvitado.ToListAsync());
        Assert.Equal(EstatusInvitacion.Utilizada, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
        Rejected(await WebController().PostVisitaInvitadoSocio(invitation.Id, PorteroId), 409, "INVITATION_NOT_AVAILABLE");
        Assert.Equal(2, (await _db.Visitas.SingleAsync()).Cantidad);
    }

    private async Task AddAdditional(EstatusMovimiento status = EstatusMovimiento.Aprobado)
    {
        (await _db.Socios.FindAsync(1L)).Adicionales.Add(new AdicionalSocio
        { Id = 1, NumeroIdentidad = "ADDITIONAL-TEST", Estatus = status, Nombre = "Test" });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Additional_route_checks_the_host_and_ignores_spoofed_member()
    {
        await AddAdditional();
        var command = new VisitaAdicionalSocioRegistradaEvent
        { CarnetId = "TEST-1", SocioId = 999, NumeroIndentidad = "ADDITIONAL-TEST" };
        Rejected(await WebController().PostVisitaAdicionalSocio(command, PorteroId), 403, "MEMBERSHIP_BLOCKED");
        await NoVisits();
        await UpdateMember(EstatusMembresia.Activa);
        Assert.Equal(200, Status(await WebController().PostVisitaAdicionalSocio(command, PorteroId)));
        var visit = Assert.Single(await _db.VisitasSocio.ToListAsync());
        Assert.Equal(1L, visit.SocioId);
        Assert.Equal(1, visit.CantidadAdicionales);
    }

    [Theory]
    [InlineData(EstatusMovimiento.Pendiente)]
    [InlineData(EstatusMovimiento.Rechazado)]
    public async Task Unapproved_additional_cannot_enter(EstatusMovimiento status)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await AddAdditional(status);
        Rejected(await WebController().PostVisitaAdicionalSocio(new VisitaAdicionalSocioRegistradaEvent
        { CarnetId = "TEST-1", NumeroIndentidad = "ADDITIONAL-TEST" }, PorteroId), 403, "ADDITIONAL_NOT_AUTHORIZED");
        await NoVisits();
    }

    [Theory]
    [InlineData("TEST-1")]
    [InlineData("GUEST-TEST")]
    [InlineData("ADDITIONAL-TEST")]
    public async Task Known_person_cannot_bypass_validation_through_manual_route(string identity)
    {
        await Invitation();
        await AddAdditional();
        Rejected(await WebController().PostVisitaManual(new VisitaManual { PorteroId = PorteroId.ToString(), NumeroIdentidad = $" {identity.ToLowerInvariant()} " }),
            409, "MANUAL_REQUIRES_CREDENTIAL");
        await NoVisits();
    }

    [Fact]
    public async Task Unregistered_manual_visitor_is_still_recorded()
    {
        Assert.Equal(200, Status(await WebController().PostVisitaManual(new VisitaManual
        { NumeroIdentidad = "SUPPLIER-TEST", PorteroId = PorteroId.ToString(), FechaHora = DateTime.Now })));
        Assert.Single(await _db.VisitasManuales.ToListAsync());
    }

    [Fact]
    public async Task Manual_route_requires_identity()
    {
        Rejected(await WebController().PostVisitaManual(new VisitaManual { PorteroId = PorteroId.ToString(), NumeroIdentidad = " " }), 400, "IDENTITY_REQUIRED");
        await NoVisits();
    }
    [Fact]
    public async Task Invitation_cannot_use_another_members_card()
    {
        await UpdateMember(EstatusMembresia.Activa);
        _db.Add(new Socio { Id = 2, SocioId = "TEST-2", NumeroCarnet = "TEST-2" });
        _db.Add(new Carnet { CarnetId = "TEST-2", SocioId = 2, Desde = DateTime.Today.AddDays(-1) });
        var invitation = new InvitacionDeSocio { SocioId = 1, NumeroCarnet = "TEST-2", NumeroIdentidad = "GUEST-TEST" };
        _db.Add(invitation);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        Rejected(await WebController().PostVisitaInvitadoSocio(invitation.Id, PorteroId), 403, "INVITATION_HOST_MISMATCH");
        await NoVisits();
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
    }

    [Fact]
    public async Task Additional_document_must_belong_to_the_card_owner()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await AddAdditional();
        Rejected(await WebController().PostVisitaAdicionalSocio(new VisitaAdicionalSocioRegistradaEvent
        { CarnetId = "TEST-1", NumeroIndentidad = "OTHER-PERSON" }, PorteroId), 403, "ADDITIONAL_NOT_AUTHORIZED");
        await NoVisits();
    }

    [Theory]
    [InlineData(false, "Portero")]
    [InlineData(true, "Socio")]
    public async Task Only_active_porters_can_record_entries(bool active, string role)
    {
        await UpdateMember(EstatusMembresia.Activa);
        var porter = await _db.UsuariosApp.FindAsync(PorteroId);
        porter.Activo = active;
        porter.Rol = role;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        Rejected(await WebController().PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId),
            403, "PORTER_NOT_AUTHORIZED");
        await NoVisits();
    }

}
