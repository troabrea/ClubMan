using ClubMan.Shared.Dto;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    private static IOptions<PresenciaOptions> PresenceOptions(bool enforce = true) => Options.Create(new PresenciaOptions
        { ExigirAnfitrion = enforce, DesdeUtc = NovemberUtc.AddHours(-1), VigenciaMinutos = 120 });
    private RegistroAccesoService PresenceWriter(DateTime? utc = null, bool enforce = true, ClubManContext db = null)
        => new(db ?? _db, new AccesoService(db ?? _db), () => utc ?? NovemberUtc, PresenceOptions(enforce));
    private Task<PresenciaDto> Presence(DateTime? utc = null, ClubManContext db = null)
        => new PresenciaService(db ?? _db, PresenceOptions()).ConsultarAsync(1, utc ?? NovemberUtc);
    private async Task<Guid> EnterPrincipal()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var result = await PresenceWriter().CarnetAsync("TEST-1", PorteroId, "entry");
        Assert.Null(result.Rechazo);
        return result.RegistroId.Value;
    }

    [Fact]
    public async Task Presence_starts_unknown_and_requires_operational_configuration()
    {
        Assert.Equal(EstadoPresencia.Desconocida, (await Presence()).Estado);
        await EnterPrincipal();
        Assert.Equal("PRESENCE_NOT_CONFIGURED", (await new PresenciaService(_db).ConsultarAsync(1, NovemberUtc)).Codigo);
        var invitation = await Invitation();
        var unconfigured = new RegistroAccesoService(_db, new AccesoService(_db), () => NovemberUtc,
            Options.Create(new PresenciaOptions { ExigirAnfitrion = true }));
        Assert.Equal("PRESENCE_NOT_CONFIGURED", (await unconfigured.InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
    }

    [Fact]
    public async Task Host_presence_is_enforced_inside_the_guest_transaction()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var invitation = await Invitation();
        Assert.Equal("HOST_PRESENCE_UNKNOWN", (await PresenceWriter().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
        var entry = await EnterPrincipal();
        Assert.Equal(EstadoPresencia.Dentro, (await Presence()).Estado);
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(1)).InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo);
        Assert.Equal(EstadoPresencia.Dentro, (await Presence(NovemberUtc.AddSeconds(1))).Estado);
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(2)).SalidaAsync(entry, PorteroId, "exit")).Rechazo);
        var second = await Invitation();
        Assert.Equal("HOST_NOT_PRESENT", (await PresenceWriter(NovemberUtc.AddSeconds(3)).InvitadoAsync(second.Id, PorteroId, null)).Rechazo.Code);
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(second.Id)).Estatus);
        Assert.Equal(1, (await _db.VisitasInvitado.SingleAsync()).Cantidad);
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
        Assert.Equal(EstadoPresencia.Desconocida, (await Presence()).Estado);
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
        Assert.Equal(EstadoPresencia.Fuera, (await Presence(NovemberUtc.AddSeconds(2), restarted)).Estado);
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
    public async Task Correction_is_audited_unknown_and_subsequent_observed_exit_is_allowed()
    {
        var entry = await EnterPrincipal();
        var writer = PresenceWriter(NovemberUtc.AddSeconds(1));
        Assert.Equal("PRESENCE_REASON_REQUIRED", (await writer.SalidaAsync(entry, PorteroId, "correction", " ", true)).Rechazo.Code);
        Assert.Null((await writer.SalidaAsync(entry, PorteroId, "correction", "Salida no confirmada", true)).Rechazo);
        Assert.Equal(EstadoPresencia.Desconocida, (await Presence(NovemberUtc.AddSeconds(1))).Estado);
        var correction = await _db.RegistrosAcceso.SingleAsync(x => x.Movimiento == MovimientoAcceso.PresenciaDesconocida);
        Assert.Equal(entry, correction.EntradaId);
        Assert.Equal("Salida no confirmada", correction.Motivo);
        Assert.Equal(PorteroId, correction.PorteroId);
        Assert.Null((await PresenceWriter(NovemberUtc.AddSeconds(2)).SalidaAsync(entry, PorteroId, "exit")).Rechazo);
        Assert.Equal(EstadoPresencia.Fuera, (await Presence(NovemberUtc.AddSeconds(2))).Estado);
    }

    [Fact]
    public async Task Historical_and_expired_entries_do_not_prove_current_presence()
    {
        await EnterPrincipal();
        Assert.Equal(EstadoPresencia.Desconocida, (await Presence(NovemberUtc.AddMinutes(120))).Estado);
        var options = Options.Create(new PresenciaOptions { DesdeUtc = NovemberUtc.AddSeconds(1), VigenciaMinutos = 120 });
        Assert.Equal(EstadoPresencia.Desconocida, (await new PresenciaService(_db, options).ConsultarAsync(1, NovemberUtc.AddMinutes(1))).Estado);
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
    public async Task Future_clock_and_simultaneous_entries_do_not_prove_presence()
    {
        var entry = await EnterPrincipal();
        Assert.Equal("ACCESS_CLOCK_ERROR", (await PresenceWriter(NovemberUtc.AddSeconds(-1)).SalidaAsync(entry, PorteroId, "exit")).Rechazo.Code);
        Assert.Null((await PresenceWriter().CarnetAsync("TEST-1", PorteroId, "simultaneous")).Rechazo);
        Assert.Equal(EstadoPresencia.Desconocida, (await Presence()).Estado);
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
                services.Configure<PresenciaOptions>(o => { o.DesdeUtc = DateTime.UtcNow.AddMinutes(-1); o.VigenciaMinutos = 120; });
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
        using var entered = await client.PostAsJsonAsync($"/api/Visitas/socio/{PorteroId}", new Carnet { CarnetId = "TEST-1" });
        Assert.Equal(System.Net.HttpStatusCode.OK, entered.StatusCode);
        Assert.Equal("", await entered.Content.ReadAsStringAsync());
        var id = Guid.Parse(Assert.Single(entered.Headers.GetValues("X-Registro-Acceso-Id")));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/Visitas/salida/{id}/{PorteroId}");
        request.Headers.Add("Idempotency-Key", "mobile-exit");
        using var exited = await client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.OK, exited.StatusCode);
        var presence = await client.GetFromJsonAsync<PresenciaDto>("/api/Visitas/presencia/socio/1");
        Assert.Equal(EstadoPresencia.Fuera, presence.Estado);
        Assert.Equal(id, presence.EntradaId);
        Assert.Equal(1, (await _db.Visitas.SingleAsync()).Cantidad);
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
