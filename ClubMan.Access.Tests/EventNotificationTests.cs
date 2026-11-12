using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using System.Collections.Concurrent;
using System.Net.Mail;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClubMan.Access.Tests;

public sealed class EventNotificationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ClubManContext _db;
    private readonly Guid _location = Guid.NewGuid();
    private readonly Guid _facility = Guid.NewGuid();

    public EventNotificationTests()
    {
        _connection.Open();
        _db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _db.Add(new Socio { Id = 1, SocioId = "member-test", NumeroCarnet = "TEST", Nombre = "Socio de prueba", Email = "socio@example.test" });
        _db.Add(new Localidad { Id = _location, Nombre = "Localidad de prueba" });
        _db.Add(new Instalacion { Id = _facility, LocalidadId = _location, Descripcion = "Salón de prueba" });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Reservation_sends_two_independent_messages()
    {
        var request = new EventoDeSocio { SocioId = 1, InstalacionId = _facility, Descripcion = "Reserva de prueba" };
        var mail = new RecordingMail();
        await new SolicitudEventoService(_db, Options.Create(mail.EmailSettings)).CrearAsync(request);
        await new ProcesadorNotificacionesEvento(_db, mail, NullLogger<ProcesadorNotificacionesEvento>.Instance)
            .ProcesarPendientesAsync();
        Assert.Equal(2, mail.Deliveries.Count);
        Assert.Contains(mail.Deliveries, x => x.Recipient == "socio@example.test");
        Assert.Contains(mail.Deliveries, x => x.Recipient == "coordinadoradeeventos@clubnautico.com.do");
    }

    private EventoDeSocio Request() => new()
    { SocioId = 1, InstalacionId = _facility, Descripcion = "Reserva de prueba", FechaHora = new DateTime(2026, 12, 15, 18, 0, 0) };

    private SolicitudEventoService Creator(ClubManContext db = null, RecordingMail mail = null) =>
        new(db ?? _db, Options.Create((mail ?? new RecordingMail()).EmailSettings));

    private ProcesadorNotificacionesEvento Worker(RecordingMail mail, Func<DateTime> clock = null, ClubManContext db = null) =>
        new(db ?? _db, mail, NullLogger<ProcesadorNotificacionesEvento>.Instance, clock);

    private ClubManContext Restart() => new(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task Pending_notifications_survive_a_new_context()
    {
        var created = await Creator().CrearAsync(Request());
        Assert.Null(created.CodigoError);
        Assert.Equal(2, await _db.NotificacionesEvento.CountAsync());
        var mail = new RecordingMail();
        using var restarted = Restart();
        await Worker(mail, db: restarted).ProcesarPendientesAsync();
        Assert.Equal(2, mail.Deliveries.Count);
        Assert.All(await _db.NotificacionesEvento.AsNoTracking().ToListAsync(), x => Assert.Equal(EstadoNotificacionEvento.Enviada, x.Estado));
        Assert.True((await _db.EventosDeSocio.AsNoTracking().SingleAsync()).NotificadoEmail);
    }

    [Fact]
    public async Task Only_failed_recipient_is_retried()
    {
        await Creator().CrearAsync(Request());
        var now = DateTime.UtcNow.AddMinutes(1);
        var mail = new RecordingMail { OnSend = (recipient, _) => recipient == "socio@example.test"
            ? Task.FromException(new SmtpException("Simulated rejection")) : Task.CompletedTask };
        await Worker(mail, () => now).ProcesarPendientesAsync();
        Assert.Equal("coordinadoradeeventos@clubnautico.com.do", Assert.Single(mail.Deliveries).Recipient);
        Assert.False((await _db.EventosDeSocio.AsNoTracking().SingleAsync()).NotificadoEmail);
        now = now.AddMinutes(5);
        mail.OnSend = (_, _) => Task.CompletedTask;
        using var restarted = Restart();
        await Worker(mail, () => now, restarted).ProcesarPendientesAsync();
        Assert.Equal(2, mail.Deliveries.Count);
        Assert.Equal(1, mail.Attempts.Count(x => x == "coordinadoradeeventos@clubnautico.com.do"));
        Assert.Equal(2, mail.Attempts.Count(x => x == "socio@example.test"));
        Assert.True((await _db.EventosDeSocio.AsNoTracking().SingleAsync()).NotificadoEmail);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-address")]
    public async Task Missing_or_invalid_member_email_does_not_prevent_events_notification(string address)
    {
        (await _db.Socios.FindAsync(1L)).Email = address;
        await _db.SaveChangesAsync();
        await Creator().CrearAsync(Request());
        var mail = new RecordingMail();
        await Worker(mail).ProcesarPendientesAsync();
        Assert.Equal("coordinadoradeeventos@clubnautico.com.do", Assert.Single(mail.Deliveries).Recipient);
        var member = await _db.NotificacionesEvento.AsNoTracking().SingleAsync(x => x.Destino == DestinoNotificacionEvento.Socio);
        Assert.Equal(EstadoNotificacionEvento.SinDestinatario, member.Estado);
        Assert.Equal(0, member.Intentos);
    }

    [Fact]
    public async Task Missing_smtp_configuration_preserves_pending_messages()
    {
        await Creator().CrearAsync(Request());
        var mail = new RecordingMail();
        mail.EmailSettings.Host = null;
        await Worker(mail).ProcesarPendientesAsync();
        Assert.Empty(mail.Attempts);
        Assert.All(await _db.NotificacionesEvento.AsNoTracking().ToListAsync(), x =>
        { Assert.Equal(EstadoNotificacionEvento.Pendiente, x.Estado); Assert.Equal(0, x.Intentos); });
    }

    [Fact]
    public async Task Repeating_request_reference_does_not_create_another_reservation_or_messages()
    {
        var request = Request();
        var first = await Creator().CrearAsync(request);
        using var restarted = Restart();
        var retry = await Creator(restarted).CrearAsync(request with { Id = 0 });
        Assert.Null(retry.CodigoError);
        Assert.Equal(first.EventoId, retry.EventoId);
        Assert.Equal(1, await _db.EventosDeSocio.CountAsync());
        Assert.Equal(2, await _db.NotificacionesEvento.CountAsync());
        var conflict = await Creator().CrearAsync(request with { Descripcion = "Otra solicitud" });
        Assert.Equal("REQUEST_REFERENCE_CONFLICT", conflict.CodigoError);
        Assert.Equal(409, conflict.StatusCode);
    }

    [Fact]
    public async Task Request_and_notifications_are_rolled_back_together()
    {
        using var failing = new FailureAfterSecondSave(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(_connection).Options);
        await Assert.ThrowsAsync<DbUpdateException>(() => Creator(failing).CrearAsync(Request()));
        Assert.Empty(await _db.EventosDeSocio.AsNoTracking().ToListAsync());
        Assert.Empty(await _db.NotificacionesEvento.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task Expired_processing_lease_is_recovered()
    {
        await Creator().CrearAsync(Request());
        var now = DateTime.UtcNow.AddMinutes(1);
        var interrupted = await _db.NotificacionesEvento.FirstAsync();
        interrupted.Estado = EstadoNotificacionEvento.EnProceso;
        interrupted.ReservaHastaUtc = now.AddMinutes(-1);
        interrupted.Intentos = 1;
        interrupted.Version = 1;
        await _db.SaveChangesAsync();
        using var restarted = Restart();
        var mail = new RecordingMail();
        await Worker(mail, () => now, restarted).ProcesarPendientesAsync();
        Assert.Equal(2, mail.Deliveries.Count);
        Assert.All(await _db.NotificacionesEvento.AsNoTracking().ToListAsync(), x => Assert.Equal(EstadoNotificacionEvento.Enviada, x.Estado));
    }

    [Fact]
    public async Task Failures_stop_after_five_attempts_per_recipient()
    {
        await Creator().CrearAsync(Request());
        var now = DateTime.UtcNow.AddMinutes(1);
        var mail = new RecordingMail { OnSend = (_, _) => Task.FromException(new SmtpException("Simulated rejection")) };
        for (var i = 0; i < 6; i++)
        { await Worker(mail, () => now).ProcesarPendientesAsync(); now = now.AddMinutes(5); }
        Assert.Equal(10, mail.Attempts.Count);
        Assert.All(await _db.NotificacionesEvento.AsNoTracking().ToListAsync(), x =>
        { Assert.Equal(EstadoNotificacionEvento.Agotada, x.Estado); Assert.Equal(5, x.Intentos); });
    }

    [Fact]
    public async Task Two_workers_do_not_send_the_same_claimed_recipient()
    {
        await Creator().CrearAsync(Request());
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mail = new RecordingMail { OnSend = async (recipient, ct) =>
        {
            if (recipient != "socio@example.test") return;
            started.TrySetResult(true);
            await release.Task.WaitAsync(ct);
        } };
        using var first = Restart(); using var second = Restart();
        var running = Worker(mail, db: first).ProcesarPendientesAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try { await Worker(mail, db: second).ProcesarPendientesAsync(); }
        finally { release.TrySetResult(true); }
        await running;
        Assert.Equal(2, mail.Deliveries.Count);
        Assert.Equal(1, mail.Attempts.Count(x => x == "socio@example.test"));
        Assert.Equal(1, mail.Attempts.Count(x => x == "coordinadoradeeventos@clubnautico.com.do"));
    }

    [Fact]
    public async Task Legacy_flag_is_reconciled_after_delivery_even_without_smtp_config()
    {
        await Creator().CrearAsync(Request());
        foreach (var row in await _db.NotificacionesEvento.ToListAsync()) row.Estado = EstadoNotificacionEvento.Enviada;
        await _db.SaveChangesAsync();
        var mail = new RecordingMail(); mail.EmailSettings.Host = null;
        using var restarted = Restart();
        await Worker(mail, db: restarted).ProcesarPendientesAsync();
        Assert.True((await _db.EventosDeSocio.AsNoTracking().SingleAsync()).NotificadoEmail);
        Assert.Empty(mail.Attempts);
    }

    [Fact]
    public async Task Payment_email_still_targets_only_the_member()
    {
        var payment = new Cobro { SocioId = 1, TotalPago = 10, Fecha = DateTime.Today };
        _db.Add(payment); await _db.SaveChangesAsync();
        var mail = new RecordingMail();
        await new EmailSenderService(_db, mail).SendCobroNotification(payment.Id);
        Assert.Equal("socio@example.test", Assert.Single(mail.Deliveries).Recipient);
        Assert.True(payment.NotificadoEmail);
        Assert.Empty(await _db.NotificacionesEvento.ToListAsync());
    }

    [Fact]
    public async Task Invalid_smtp_configuration_does_not_consume_attempts()
    {
        await Creator().CrearAsync(Request());
        var mail = new RecordingMail(); mail.EmailSettings.From = "invalid-from";
        await Worker(mail).ProcesarPendientesAsync();
        Assert.Empty(mail.Attempts);
        Assert.All(await _db.NotificacionesEvento.ToListAsync(), x => Assert.Equal(0, x.Intentos));
    }

    [Fact]
    public async Task Later_movement_reference_change_does_not_break_creation_retry()
    {
        var request = Request(); var reference = request.MovimientoId;
        var created = await Creator().CrearAsync(request);
        var original = request with { MovimientoId = reference, Id = 0 };
        (await _db.EventosDeSocio.FindAsync(created.EventoId)).MovimientoId = Guid.NewGuid();
        await _db.SaveChangesAsync();
        var retry = await Creator().CrearAsync(original);
        Assert.Null(retry.CodigoError);
        Assert.Equal(created.EventoId, retry.EventoId);
        Assert.Equal(2, await _db.NotificacionesEvento.CountAsync());
    }

    [Fact]
    public async Task Mobile_http_submission_persists_request_and_queue_without_sending_inline()
    {
        using var web = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddDbContext<ClubManContext>(options => options.UseSqlite(_connection));
            services.Configure<EmailSettings>(_ => { });
            services.AddScoped<SolicitudEventoService>();
            services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                .AddApplicationPart(typeof(ClubMan.WebApi.Controllers.EventoController).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var upstream = web.CreateClient();
        using var mobile = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton<IHttpClientFactory>(new MailClientFactory(upstream));
            services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                .AddApplicationPart(typeof(ClubMan.AppApi.Controllers.EventoController).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var client = mobile.CreateClient();
        var request = Request();
        using var first = await client.PostAsJsonAsync("api/Evento", request);
        using var retry = await client.PostAsJsonAsync("api/Evento", request);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(1, await _db.EventosDeSocio.CountAsync());
        Assert.Equal(2, await _db.NotificacionesEvento.CountAsync());
        Assert.All(await _db.NotificacionesEvento.ToListAsync(), x => Assert.Equal(0, x.Intentos));
        using var conflict = await client.PostAsJsonAsync("api/Evento", request with { Personas = 15 });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("REQUEST_REFERENCE_CONFLICT", await conflict.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Client_edit_cannot_forge_delivery_confirmation()
    {
        var created = await Creator().CrearAsync(Request());
        var payload = (await _db.EventosDeSocio.AsNoTracking().SingleAsync()) with { NotificadoEmail = true };
        var controller = new ClubMan.WebApi.Controllers.EventoController(_db,
            NullLogger<ClubMan.WebApi.Controllers.EventoController>.Instance,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, Creator());
        Assert.IsType<OkResult>(await controller.Put(payload));
        Assert.False((await _db.EventosDeSocio.AsNoTracking().SingleAsync()).NotificadoEmail);
    }

    private sealed class MailClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public MailClientFactory(HttpClient client) => _client = client;
        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class FailureAfterSecondSave : ClubManContext
    {
        private int _saves;
        public FailureAfterSecondSave(DbContextOptions options) : base(options) { }
        public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            var result = await base.SaveChangesAsync(ct);
            if (++_saves == 2) throw new DbUpdateException("Simulated SQL failure after notification insert");
            return result;
        }
    }

    private sealed class RecordingMail : IMyEmailService
    {
        public EmailSettings EmailSettings { get; } = new()
        { Host = "smtp.example.test", From = "club@example.test", Port = 587, Recipient = "coordinadoradeeventos@clubnautico.com.do" };
        public ConcurrentQueue<(string Recipient, string Subject, string Body)> Deliveries { get; } = new();
        public ConcurrentQueue<string> Attempts { get; } = new();
        public Func<string, CancellationToken, Task> OnSend { get; set; } = (_, _) => Task.CompletedTask;
        public async Task SendEmailAsync(string subject, string body, string recipient = null, CancellationToken cancellationToken = default)
        {
            Attempts.Enqueue(recipient);
            await OnSend(recipient, cancellationToken);
            Deliveries.Enqueue((recipient, subject, body));
        }
    }

    public void Dispose() { _db.Dispose(); _connection.Dispose(); }
}
