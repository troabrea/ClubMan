using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    private RegistroAccesoService PresenceWriter(DateTime? utc = null, ClubManContext db = null)
        => new(db ?? _db, new AccesoService(db ?? _db), () => utc ?? NovemberUtc);
    private Task<PresenciaDto> Presence(DateTime? utc = null, ClubManContext db = null)
        => new PresenciaService(db ?? _db).ConsultarAsync(1, utc ?? NovemberUtc);
    private async Task RecordHostEntry(DateTime? utc = null, string carnetId = "TEST-1")
    {
        var result = await PresenceWriter(utc ?? DateTime.UtcNow).CarnetAsync(carnetId, PorteroId, null);
        Assert.Null(result.Rechazo);
    }
    private async Task<Guid> EnterPrincipal()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var result = await PresenceWriter().CarnetAsync("TEST-1", PorteroId, "entry");
        Assert.Null(result.Rechazo);
        return result.RegistroId.Value;
    }

    [Fact]
    public async Task Guest_requires_a_previous_host_entry_today_without_configuration()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await PresenceWriter().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
        Assert.Equal(EstadoPresencia.Fuera, (await Presence()).Estado);
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
        await NoVisits();
        await EnterPrincipal();
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(1)).InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo);
        Assert.Equal("HOST_ENTERED_TODAY", (await Presence()).Codigo);
    }

    [Fact]
    public async Task Exit_does_not_invalidate_the_host_entry_for_guest_admission()
    {
        var entry = await EnterPrincipal();
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(1)).SalidaAsync(entry, PorteroId, "exit")).Rechazo);
        var invitation = await Invitation();
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(2)).InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo);
        Assert.Equal(EstatusInvitacion.Utilizada, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
        Assert.Equal(1, (await _db.VisitasInvitado.SingleAsync()).Cantidad);
    }

    [Theory]
    [InlineData(3, 59, 59, false)]
    [InlineData(4, 0, 0, true)]
    [InlineData(15, 59, 59, true)]
    [InlineData(16, 0, 0, true)]
    [InlineData(16, 0, 1, false)]
    public async Task Guest_uses_the_local_day_and_excludes_future_host_entries(int hour, int minute, int second, bool allowed)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(new DateTime(2026, 11, 3, hour, minute, second, DateTimeKind.Utc));
        var invitation = await Invitation();
        var result = await PresenceWriter().InvitadoAsync(invitation.Id, PorteroId, null);
        if (allowed) Assert.Null(result.Rechazo);
        else
        {
            Assert.Equal("HOST_ENTRY_REQUIRED", result.Rechazo.Code);
            Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
            Assert.Empty(await _db.VisitasInvitado.ToListAsync());
        }
    }

    [Fact]
    public async Task Different_UTC_dates_within_one_club_day_allow_the_guest()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(new DateTime(2026, 11, 3, 23, 0, 0, DateTimeKind.Utc));
        var invitation = await Invitation();
        Assert.Null((await PresenceWriter(new DateTime(2026, 11, 4, 3, 59, 59, DateTimeKind.Utc))
            .InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo);
    }

    [Fact]
    public async Task Another_members_entry_does_not_authorize_the_host()
    {
        _db.Add(new Socio { Id = 2, SocioId = "TEST-2", NumeroCarnet = "TEST-2" });
        _db.Add(new Carnet { CarnetId = "TEST-2", SocioId = 2, Desde = new DateTime(2000, 1, 1) });
        await _db.SaveChangesAsync();
        await RecordHostEntry(NovemberUtc, "TEST-2");
        await UpdateMember(EstatusMembresia.Activa);
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await PresenceWriter().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
    }

    [Theory]
    [InlineData(TipoCarnet.Dependiente)]
    [InlineData(TipoCarnet.Huesped)]
    [InlineData(TipoCarnet.Adicional)]
    public async Task Family_member_entry_never_establishes_host_presence(TipoCarnet type)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Tipo = type);
        Assert.Null((await PresenceWriter().CarnetAsync("TEST-1", PorteroId, null)).Rechazo);
        Assert.Equal(EstadoPresencia.Fuera, (await Presence()).Estado);
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await PresenceWriter().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
    }

    [Fact]
    public async Task Exit_is_allowed_after_member_is_blocked_and_does_not_change_entry_counts()
    {
        var entry = await EnterPrincipal();
        await UpdateMember(EstatusMembresia.Bloqueada);
        await ThreePendingInvoices();
        await UpdateCard(c => c.Estatus = EstatusCarnet.Bloqueado);
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(1)).SalidaAsync(entry, PorteroId, "exit")).Rechazo);
        using var restarted = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(NovemberUtc.AddSeconds(2), restarted)).Estado);
        Assert.Equal(1, (await _db.Visitas.SingleAsync()).Cantidad);
        Assert.Equal(1, (await _db.VisitasSocio.SingleAsync()).Cantidad);
        var report = Assert.IsType<PaginaAccesosDto>(Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await WebAt(NovemberUtc).GetDetalle(2026, 11)).Value);
        Assert.Single(report.Items);
    }

    [Fact]
    public async Task Exit_replay_keeps_same_receipt_and_cannot_close_entry_twice()
    {
        var entry = await EnterPrincipal();
        var writer = PresenceWriter(NovemberUtc.AddSeconds(1));
        var first = await writer.SalidaAsync(entry, PorteroId, "exit");
        var retry = await writer.SalidaAsync(entry, PorteroId, "exit");
        Assert.Equal(first.RegistroId, retry.RegistroId);
        Assert.Equal("ENTRY_ALREADY_CLOSED", (await writer.SalidaAsync(entry, PorteroId, "other-exit")).Rechazo.Code);
        Assert.Equal("OPERATION_KEY_CONFLICT", (await writer.SalidaAsync(Guid.NewGuid(), PorteroId, "exit")).Rechazo.Code);
        Assert.Equal(2, await _db.RegistrosAcceso.CountAsync());
        Assert.Equal("OPERATION_KEY_REQUIRED", (await writer.SalidaAsync(entry, PorteroId, null)).Rechazo.Code);
    }

    [Fact]
    public async Task Correction_is_audited_without_invalidating_the_daily_entry()
    {
        var entry = await EnterPrincipal();
        var writer = PresenceWriter(NovemberUtc.AddSeconds(1));
        Assert.Equal("PRESENCE_REASON_REQUIRED", (await writer.SalidaAsync(entry, PorteroId, "correction", " ", true)).Rechazo.Code);
        Assert.Null((await writer.SalidaAsync(entry, PorteroId, "correction", "Salida no confirmada", true)).Rechazo);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(NovemberUtc.AddSeconds(1))).Estado);
        var correction = await _db.RegistrosAcceso.SingleAsync(x => x.Movimiento == MovimientoAcceso.PresenciaDesconocida);
        Assert.Equal(entry, correction.EntradaId);
        Assert.Equal("Salida no confirmada", correction.Motivo);
        Assert.Equal(PorteroId, correction.PorteroId);
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(2)).SalidaAsync(entry, PorteroId, "exit")).Rechazo);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(NovemberUtc.AddSeconds(2))).Estado);
    }

    [Fact]
    public async Task Host_entry_lasts_until_local_midnight_without_a_duration_limit()
    {
        await EnterPrincipal();
        var beforeMidnight = new DateTime(2026, 11, 4, 3, 59, 59, DateTimeKind.Utc);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(beforeMidnight)).Estado);
        Assert.Equal(EstadoPresencia.Fuera, (await Presence(beforeMidnight.AddSeconds(1))).Estado);
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await PresenceWriter(beforeMidnight.AddSeconds(1))
            .InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
    }

    [Fact]
    public async Task Closing_an_older_entry_does_not_override_a_newer_entry()
    {
        var first = await EnterPrincipal();
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(1)).CarnetAsync("TEST-1", PorteroId, "new-entry")).Rechazo);
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(2)).SalidaAsync(first, PorteroId, "old-exit")).Rechazo);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(NovemberUtc.AddSeconds(2))).Estado);
    }

    [Fact]
    public async Task Failed_exit_save_rolls_back_presence_and_audit()
    {
        var entry = await EnterPrincipal();
        using var failing = new FailingSaveContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        await Assert.ThrowsAsync<DbUpdateException>(() => PresenceWriter(NovemberUtc.AddSeconds(1), db: failing).SalidaAsync(entry, PorteroId, "exit"));
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(NovemberUtc.AddSeconds(2))).Estado);
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
    }

    [Fact]
    public async Task Inactive_porter_cannot_change_presence()
    {
        var entry = await EnterPrincipal();
        (await _db.UsuariosApp.FindAsync(PorteroId)).Activo = false;
        await _db.SaveChangesAsync();
        Assert.Equal("PORTER_NOT_AUTHORIZED", (await PresenceWriter().SalidaAsync(entry, PorteroId, "exit")).Rechazo.Code);
        Assert.Single(await _db.RegistrosAcceso.ToListAsync());
    }
}

public sealed partial class AccessTests
{
    [Fact]
    public async Task Exit_clock_validation_and_simultaneous_host_entries_preserve_daily_eligibility()
    {
        var entry = await EnterPrincipal();
        Assert.Equal("ACCESS_CLOCK_ERROR", (await PresenceWriter(NovemberUtc.AddSeconds(-1)).SalidaAsync(entry, PorteroId, "exit")).Rechazo.Code);
        Assert.Null((await PresenceWriter().CarnetAsync("TEST-1", PorteroId, "simultaneous")).Rechazo);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence()).Estado);
    }

    [Fact]
    public async Task Mobile_http_receipt_links_exit_to_entry_and_keeps_legacy_body()
    {
        await UpdateMember(EstatusMembresia.Activa);
        using var web = new Microsoft.AspNetCore.TestHost.TestServer(new Microsoft.AspNetCore.Hosting.WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddHttpContextAccessor();
                services.AddDbContext<ClubManContext>(
                    options => options.UseSqlite(_connection));
                services.AddScoped<AccesoService>();
                services.AddScoped<RegistroAccesoService>();
                services.AddScoped<PresenciaService>();
                services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                    .AddApplicationPart(typeof(ClubMan.WebApi.Controllers.VisitasController).Assembly);
            }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var upstream = web.CreateClient();
        using var mobile = new Microsoft.AspNetCore.TestHost.TestServer(new Microsoft.AspNetCore.Hosting.WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddHttpContextAccessor();
                services.AddSingleton<IHttpClientFactory>(new ClientFactory(upstream));
                services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                    .AddApplicationPart(typeof(ClubMan.AppApi.Controllers.VisitasController).Assembly);
            }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var client = mobile.CreateClient();
        var invitation = await Invitation();
        var guestUrl = $"/api/Visitas/socio/invitacion/{invitation.Id}/{PorteroId}";
        using var rejected = await client.PostAsync(guestUrl, null);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Contains("HOST_ENTRY_REQUIRED", await rejected.Content.ReadAsStringAsync());
        using var entered = await client.PostAsJsonAsync($"/api/Visitas/socio/{PorteroId}", new Carnet { CarnetId = "TEST-1" });
        Assert.Equal(System.Net.HttpStatusCode.OK, entered.StatusCode);
        Assert.Equal("", await entered.Content.ReadAsStringAsync());
        var id = Guid.Parse(Assert.Single(entered.Headers.GetValues("X-Registro-Acceso-Id")));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/Visitas/salida/{id}/{PorteroId}");
        request.Headers.Add("Idempotency-Key", "mobile-exit");
        using var exited = await client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.OK, exited.StatusCode);
        var presence = await client.GetFromJsonAsync<PresenciaDto>("/api/Visitas/presencia/socio/1");
        Assert.Equal(EstadoPresencia.Dentro, presence.Estado);
        Assert.Equal(id, presence.EntradaId);
        Assert.Equal(1, (await _db.Visitas.SingleAsync()).Cantidad);
        using var admitted = await client.PostAsync(guestUrl, null);
        Assert.Equal(System.Net.HttpStatusCode.OK, admitted.StatusCode);
        Assert.Equal(1, (await _db.VisitasInvitado.SingleAsync()).Cantidad);
    }
}

public sealed partial class AccessTests
{
    [Fact]
    public async Task Concurrent_exits_create_one_movement_without_changing_visits()
    {
        var entry = await EnterPrincipal();
        var path = Path.GetTempFileName();
        try
        {
            using (var copy = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            { copy.Open(); _connection.BackupDatabase(copy); }
            async Task<ResultadoRegistroAcceso> Exit(string key)
            {
                using var db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>()
                    .UseSqlite($"Data Source={path};Default Timeout=10").Options);
                return await PresenceWriter(NovemberUtc.AddSeconds(1), db: db).SalidaAsync(entry, PorteroId, key);
            }
            var results = await Task.WhenAll(Task.Run(() => Exit("first-exit")), Task.Run(() => Exit("second-exit")));
            Assert.Single(results.Where(x => x.Rechazo == null));
            Assert.Equal("ENTRY_ALREADY_CLOSED", Assert.Single(results.Where(x => x.Rechazo != null)).Rechazo.Code);
            using var verify = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite($"Data Source={path}").Options);
            Assert.Equal(2, await verify.RegistrosAcceso.CountAsync());
            Assert.Equal(1, (await verify.Visitas.SingleAsync()).Cantidad);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(path); }
    }
}
