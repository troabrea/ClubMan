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
    private RegistroAccesoService WriterAt(DateTime? utc = null, ClubManContext db = null)
        => new(db ?? _db, new AccesoService(db ?? _db), () => utc ?? NovemberUtc);
    private Task<bool> HostEnteredToday(DateTime? utc = null, ClubManContext db = null)
        => new EntradaAnfitrionService(db ?? _db).TieneEntradaPreviaAsync(1, utc ?? NovemberUtc);
    private async Task RecordHostEntry(DateTime? utc = null, string carnetId = "TEST-1")
    {
        var result = await WriterAt(utc ?? DateTime.UtcNow).CarnetAsync(carnetId, PorteroId, null);
        Assert.Null(result.Rechazo);
    }

    [Fact]
    public async Task Guest_requires_a_previous_host_entry_today()
    {
        await UpdateMember(EstatusMembresia.Activa);
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await WriterAt().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
        Assert.False(await HostEnteredToday());
        Assert.Equal(EstatusInvitacion.Sometida, (await _db.InvitacionesDeSocio.FindAsync(invitation.Id)).Estatus);
        await NoVisits();
        await RecordHostEntry(NovemberUtc);
        Assert.Null((await WriterAt(NovemberUtc.AddSeconds(1)).InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo);
        Assert.True(await HostEnteredToday());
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
        var result = await WriterAt().InvitadoAsync(invitation.Id, PorteroId, null);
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
        Assert.Null((await WriterAt(new DateTime(2026, 11, 4, 3, 59, 59, DateTimeKind.Utc))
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
        Assert.Equal("HOST_ENTRY_REQUIRED", (await WriterAt().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
    }

    [Theory]
    [InlineData(TipoCarnet.Dependiente)]
    [InlineData(TipoCarnet.Huesped)]
    [InlineData(TipoCarnet.Adicional)]
    public async Task Family_member_entry_never_substitutes_for_the_host(TipoCarnet type)
    {
        await UpdateMember(EstatusMembresia.Activa);
        await UpdateCard(c => c.Tipo = type);
        Assert.Null((await WriterAt().CarnetAsync("TEST-1", PorteroId, null)).Rechazo);
        Assert.False(await HostEnteredToday());
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await WriterAt().InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
    }

    [Fact]
    public async Task Host_entry_lasts_until_local_midnight_without_a_duration_limit()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(NovemberUtc);
        var beforeMidnight = new DateTime(2026, 11, 4, 3, 59, 59, DateTimeKind.Utc);
        Assert.True(await HostEnteredToday(beforeMidnight));
        Assert.False(await HostEnteredToday(beforeMidnight.AddSeconds(1)));
        var invitation = await Invitation();
        Assert.Equal("HOST_ENTRY_REQUIRED", (await WriterAt(beforeMidnight.AddSeconds(1))
            .InvitadoAsync(invitation.Id, PorteroId, null)).Rechazo.Code);
    }

    [Fact]
    public async Task Mobile_HTTP_admission_enforces_daily_host_entry_and_keeps_legacy_body()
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
        Assert.NotEqual(Guid.Empty, Guid.Parse(Assert.Single(entered.Headers.GetValues("X-Registro-Acceso-Id"))));
        using var admitted = await client.PostAsync(guestUrl, null);
        Assert.Equal(System.Net.HttpStatusCode.OK, admitted.StatusCode);
        Assert.Equal(1, (await _db.VisitasInvitado.SingleAsync()).Cantidad);
    }

    [Fact]
    public async Task Daily_host_entry_survives_a_new_database_context()
    {
        await UpdateMember(EstatusMembresia.Activa);
        await RecordHostEntry(NovemberUtc);
        using var restarted = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        Assert.True(await HostEnteredToday(NovemberUtc.AddHours(3), restarted));
        Assert.False(await HostEnteredToday(NovemberUtc.AddDays(1), restarted));
    }
}
