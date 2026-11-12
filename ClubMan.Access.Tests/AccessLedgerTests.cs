using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using WebVisitas = ClubMan.WebApi.Controllers.VisitasController;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    private static readonly DateTime NovemberUtc = new(2026, 11, 3, 16, 0, 0, DateTimeKind.Utc);

    private WebVisitas WebAt(DateTime now, ClubManContext db = null) => new(db ?? _db, NullLogger<WebVisitas>.Instance, _accessor,
        new RegistroAccesoService(db ?? _db, new AccesoService(db ?? _db), () => now))
        { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };

    [Fact]
    public async Task Ledger_and_report_identify_the_dependent_and_the_owner_separately()
    {
        await UpdateMember(EstatusMembresia.Activa);
        (await _db.Socios.FindAsync(1L)).Nombre = "Titular de prueba";
        await _db.SaveChangesAsync();
        await UpdateCard(c => { c.Tipo = TipoCarnet.Dependiente; c.Nombre = "Dependiente de prueba"; c.NumeroIdentidad = "DEP-123"; c.ReferenciaId = 27; });
        Assert.Equal(200, Status(await WebAt(NovemberUtc).PostVisitaSocio(new Carnet { CarnetId = "TEST-1", Tipo = TipoCarnet.Principal }, PorteroId)));
        var row = Assert.Single(await _db.RegistrosAcceso.AsNoTracking().ToListAsync());
        Assert.Equal("Dependiente de prueba", row.Nombre);
        Assert.Equal(TipoPersonaAcceso.Dependiente, row.TipoPersona);
        Assert.Equal(27L, row.ReferenciaPersonaId);
        Assert.Equal(1L, row.SocioId);
        Assert.Equal(PorteroId, row.PorteroId);
        Assert.Equal(NovemberUtc, row.FechaHoraUtc);
        Assert.Equal(DateTimeKind.Utc, row.FechaHoraUtc.Kind);
        var report = Assert.IsType<PaginaAccesosDto>(Assert.IsType<OkObjectResult>(await WebAt(NovemberUtc).GetDetalle(2026, 11)).Value);
        var person = Assert.Single(report.Items);
        Assert.Equal("Dependiente de prueba", person.Nombre);
        Assert.Equal("Titular de prueba", person.NombreTitular);
    }

    [Fact]
    public async Task Retry_survives_a_new_database_context_and_key_conflict_is_rejected()
    {
        await UpdateMember(EstatusMembresia.Activa);
        _accessor.HttpContext.Request.Headers["Idempotency-Key"] = "persistent-operation";
        Assert.Equal(200, Status(await WebAt(NovemberUtc).PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
        using var restarted = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        Assert.Equal(200, Status(await WebAt(NovemberUtc, restarted).PostVisitaSocio(new Carnet { CarnetId = "TEST-1" }, PorteroId)));
        Rejected(await WebAt(NovemberUtc).PostVisitaSocio(new Carnet { CarnetId = "OTHER-CARD" }, PorteroId), 409, "OPERATION_KEY_CONFLICT");
        Assert.Single(await _db.RegistrosAcceso.AsNoTracking().ToListAsync());
        Assert.Equal(1, (await _db.Visitas.AsNoTracking().SingleAsync()).Cantidad);
    }

    [Fact]
    public async Task Guest_retry_with_same_key_does_not_consume_another_visit()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(NovemberUtc.AddSeconds(-1));
        var invitation = await Invitation();
        _accessor.HttpContext.Request.Headers["Idempotency-Key"] = "guest-operation";
        Assert.Equal(200, Status(await WebAt(NovemberUtc).PostVisitaInvitadoSocio(invitation.Id, PorteroId)));
        Assert.Equal(200, Status(await WebAt(NovemberUtc).PostVisitaInvitadoSocio(invitation.Id, PorteroId)));
        Assert.Equal(200, Status(await WebAt(NovemberUtc.AddDays(1)).PostVisitaInvitadoSocio(invitation.Id, PorteroId)));
        Assert.Equal(1, (await _db.VisitasInvitado.SingleAsync()).Cantidad);
        Assert.Equal(2, await _db.RegistrosAcceso.CountAsync());
    }

    [Fact]
    public async Task Legacy_counts_and_document_formatting_do_not_reset_the_limit()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(NovemberUtc.AddSeconds(-1));
        _db.Add(new VisitasInvitado { Id = "legacy", NumeroIdentidad = "g.u.e.s.t-test", Ano = 2026, Mes = 11, Cantidad = 2 });
        await _db.SaveChangesAsync();
        var invitation = await Invitation();
        Rejected(await WebAt(NovemberUtc).PostVisitaInvitadoSocio(invitation.Id, PorteroId), 403, "GUEST_MONTHLY_LIMIT_REACHED");
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
        Assert.Equal(2, (await _db.VisitasInvitado.SingleAsync()).Cantidad);
    }

    [Fact]
    public async Task Month_changes_at_midnight_in_Santo_Domingo()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var first = await Invitation(); var second = await Invitation(); var third = await Invitation();
        var beforeMidnight = new DateTime(2026, 12, 1, 3, 59, 0, DateTimeKind.Utc);
        var afterMidnight = beforeMidnight.AddMinutes(1);
        await RecordHostEntry(beforeMidnight);
        Assert.Equal(200, Status(await WebAt(beforeMidnight).PostVisitaInvitadoSocio(first.Id, PorteroId)));
        Assert.Equal(200, Status(await WebAt(beforeMidnight).PostVisitaInvitadoSocio(second.Id, PorteroId)));
        Rejected(await WebAt(beforeMidnight).PostVisitaInvitadoSocio(third.Id, PorteroId), 403, "GUEST_MONTHLY_LIMIT_REACHED");
        Rejected(await WebAt(afterMidnight).PostVisitaInvitadoSocio(third.Id, PorteroId), 403, "HOST_ENTRY_REQUIRED");
        await RecordHostEntry(afterMidnight);
        Assert.Equal(200, Status(await WebAt(afterMidnight).PostVisitaInvitadoSocio(third.Id, PorteroId)));
        var rows = await _db.RegistrosAcceso.Where(x => x.TipoPersona == TipoPersonaAcceso.Invitado).ToListAsync();
        Assert.Equal(2, rows.Count(x => x.Periodo == "2026_11"));
        Assert.Single(rows.Where(x => x.Periodo == "2026_12"));
    }

    [Fact]
    public async Task Save_failure_rolls_back_invitation_ledger_and_all_counters()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(NovemberUtc.AddSeconds(-1));
        var invitation = await Invitation();
        using var failing = new FailingSaveContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        await Assert.ThrowsAsync<DbUpdateException>(() => WebAt(NovemberUtc, failing).PostVisitaInvitadoSocio(invitation.Id, PorteroId));
        Assert.Equal(1, (await _db.Visitas.SingleAsync()).Cantidad);
        Assert.Equal(1, (await _db.VisitasSocio.SingleAsync()).Cantidad);
        Assert.Empty(await _db.VisitasInvitado.ToListAsync());
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.AsNoTracking().SingleAsync()).Estatus);
    }

    [Fact]
    public async Task Last_guest_slot_admits_only_one_of_two_concurrent_requests()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(NovemberUtc.AddSeconds(-1));
        var first = await Invitation(); var second = await Invitation(); var third = await Invitation();
        Assert.Equal(200, Status(await WebAt(NovemberUtc).PostVisitaInvitadoSocio(first.Id, PorteroId)));
        var path = Path.GetTempFileName();
        try
        {
            using (var copy = new SqliteConnection($"Data Source={path}"))
            { copy.Open(); _connection.BackupDatabase(copy); }
            async Task<ResultadoRegistroAcceso> Enter(Guid invitationId)
            {
                using var connection = new SqliteConnection($"Data Source={path};Default Timeout=10");
                await connection.OpenAsync();
                using var db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(connection).Options);
                return await new RegistroAccesoService(db, new AccesoService(db), () => NovemberUtc)
                    .InvitadoAsync(invitationId, PorteroId, null);
            }
            var results = await Task.WhenAll(Task.Run(() => Enter(second.Id)), Task.Run(() => Enter(third.Id)));
            Assert.Single(results.Where(x => x.Rechazo == null));
            Assert.Equal("GUEST_MONTHLY_LIMIT_REACHED", Assert.Single(results.Where(x => x.Rechazo != null)).Rechazo.Code);
            using var verify = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite($"Data Source={path}").Options);
            Assert.Equal(2, (await verify.VisitasInvitado.SingleAsync()).Cantidad);
            Assert.Equal(3, await verify.RegistrosAcceso.CountAsync());
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

    [Theory]
    [InlineData(0, 11, 1, 50)]
    [InlineData(2026, 13, 1, 50)]
    [InlineData(2026, 11, 0, 50)]
    [InlineData(2026, 11, 1, 201)]
    public async Task Detail_report_rejects_invalid_ranges(int year, int month, int page, int size)
        => Assert.Equal(400, Status(await WebController().GetDetalle(year, month, page, size)));

    [Fact]
    public async Task Manual_retry_returns_the_same_saved_visit()
    {
        _accessor.HttpContext.Request.Headers["Idempotency-Key"] = "manual-operation";
        var request = new VisitaManual { PorteroId = PorteroId.ToString(), NumeroIdentidad = "SUPPLIER-TEST", Nombre = "Visitante de prueba" };
        var first = Assert.IsType<VisitaManual>(Assert.IsType<OkObjectResult>(await WebAt(NovemberUtc).PostVisitaManual(request)).Value);
        var second = Assert.IsType<VisitaManual>(Assert.IsType<OkObjectResult>(await WebAt(NovemberUtc).PostVisitaManual(request)).Value);
        Assert.Equal(first.Id, second.Id);
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
        Assert.Single(await _db.VisitasManuales.ToListAsync());
    }

    [Fact]
    public async Task Invitation_creation_reports_limit_even_without_a_policy_row()
    {
        await UpdateMember(EstatusMembresia.Activa);
        _db.Add(new VisitasInvitado { Id = "old-guest", NumeroIdentidad = "GUEST-TEST", Ano = 2026, Mes = 11, Cantidad = 2 });
        await _db.SaveChangesAsync();
        var controller = new ClubMan.WebApi.Controllers.AppEventsController(_db,
            NullLogger<ClubMan.WebApi.Controllers.AppEventsController>.Instance, _accessor, new AccesoService(_db),
            new RegistroAccesoService(_db, new AccesoService(_db)))
            { ControllerContext = new ControllerContext { HttpContext = _accessor.HttpContext } };
        var response = await controller.AddInvitationRequest(new ClubMan.Shared.Events.SolicitarInvitadoEvent(Guid.NewGuid(), "TEST-1", new DateTime(2026, 11, 15),
            "guest.test", "Prueba", "", ""));
        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Empty(await _db.InvitacionesDeSocio.ToListAsync());
    }

    [Theory]
    [InlineData("guesttest")]
    [InlineData("guest.test")]
    [InlineData("GUEST/TEST")]
    public async Task Manual_route_cannot_bypass_guest_validation_by_reformatting_document(string identity)
    {
        await Invitation();
        Rejected(await WebAt(NovemberUtc).PostVisitaManual(new VisitaManual
        { PorteroId = PorteroId.ToString(), NumeroIdentidad = identity }), 409, "MANUAL_REQUIRES_CREDENTIAL");
        await NoVisits();
    }

    private sealed class FailingSaveContext : ClubManContext
    {
        public FailingSaveContext(DbContextOptions options) : base(options) { }
        public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            await base.SaveChangesAsync(ct);
            throw new DbUpdateException("Simulated failure after SQL writes");
        }
    }
}
