using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace ClubMan.Access.Tests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CLUBMAN_TEST_SQLSERVER")))
            Skip = "Requiere SQL Server de pruebas explícito en CLUBMAN_TEST_SQLSERVER; no utiliza appsettings.";
    }
}

public sealed class SqlServerAccessTests : IAsyncLifetime
{
    private readonly string _database = "ClubMan_AccessTests_" + Guid.NewGuid().ToString("N");
    private readonly Guid _porter = Guid.NewGuid();
    private string _masterConnection;
    private string _testConnection;
    private bool _created;

    public async Task InitializeAsync()
    {
        var settings = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CLUBMAN_TEST_SQLSERVER"))
            { InitialCatalog = "master" };
        _masterConnection = settings.ConnectionString;
        await MasterCommand($"CREATE DATABASE [{_database}]");
        _created = true;
        settings.InitialCatalog = _database;
        _testConnection = settings.ConnectionString;
        using var db = Database();
        await db.Database.EnsureCreatedAsync();
        BalanceTestData.Create(db);
        db.Add(new UsuarioApp { Id = _porter, UsuarioId = "test-porter", Rol = "Portero", Activo = true });
        db.Add(new Socio { Id = 1, SocioId = "test-member", NumeroCarnet = "test-card" });
        db.Add(new Carnet { CarnetId = "test-card", SocioId = 1, Desde = new DateTime(2000, 1, 1) });
        await db.SaveChangesAsync();
    }

    [SqlServerFact]
    public async Task SqlServer_presence_exit_and_guest_admission_share_the_access_lock()
    {
        using var db = Database();
        var now = DateTime.UtcNow;
        var options = Options.Create(new PresenciaOptions { ExigirAnfitrion = true, DesdeUtc = now.AddMinutes(-1), VigenciaMinutos = 120 });
        var entered = await new RegistroAccesoService(db, new AccesoService(db), () => now, options).CarnetAsync("test-card", _porter, "entry");
        var invitation = new InvitacionDeSocio { SocioId = 1, NumeroCarnet = "test-card", NumeroIdentidad = "guest-test" };
        db.Add(invitation); await db.SaveChangesAsync();
        using var exitDb = Database(); using var guestDb = Database();
        var results = await Task.WhenAll(
            new RegistroAccesoService(exitDb, new AccesoService(exitDb), () => now.AddSeconds(1), options).SalidaAsync(entered.RegistroId.Value, _porter, "exit"),
            new RegistroAccesoService(guestDb, new AccesoService(guestDb), () => now.AddSeconds(2), options).InvitadoAsync(invitation.Id, _porter, "guest"));
        Assert.Null(results[0].Rechazo);
        Assert.True(results[1].Rechazo == null || results[1].Rechazo.Code == "HOST_NOT_PRESENT");
        Assert.Equal(ClubMan.Shared.Dto.EstadoPresencia.Fuera,
            (await new PresenciaService(db, options).ConsultarAsync(1, now.AddSeconds(3))).Estado);
        Assert.Equal(results[1].Rechazo == null ? 1 : 0,
            await db.RegistrosAcceso.CountAsync(x => x.TipoPersona == TipoPersonaAcceso.Invitado));
    }

    [SqlServerFact]
    public async Task SqlServer_presence_migration_preserves_old_entries_and_is_repeatable()
    {
        using var db = Database();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE [RegistroAcceso]");
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE [__EFMigrationsHistory] ([MigrationId] nvarchar(150) NOT NULL PRIMARY KEY, [ProductVersion] nvarchar(32) NOT NULL)");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO [__EFMigrationsHistory] VALUES (N'20261103132313_NotificacionesEventoPersistidas', N'6.0.12')");
        var migrator = db.GetService<IMigrator>();
        var original = migrator.GenerateScript("20230616105652_TablaDeCortesias", "20261103122806_RegistroIndividualAccesos",
            MigrationsSqlGenerationOptions.Idempotent);
        var upgrade = migrator.GenerateScript("20261103132313_NotificacionesEventoPersistidas", "20261103160000_SalidasYPresencia",
            MigrationsSqlGenerationOptions.Idempotent);
        async Task Apply(string script)
        {
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                .Where(x => !string.IsNullOrWhiteSpace(x))) await db.Database.ExecuteSqlRawAsync(batch);
        }
        await Apply(original);
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO [RegistroAcceso]
            ([Id],[FechaHoraUtc],[Periodo],[SocioId],[TipoPersona],[PorteroId],[HuellaOperacion])
            VALUES ({id},{DateTime.UtcNow},{"2026_11"},{1L},{0},{_porter},{"old-test-entry"})");
        await Apply(upgrade); await Apply(upgrade);
        var entry = await db.RegistrosAcceso.SingleAsync();
        Assert.Equal(id, entry.Id);
        Assert.Equal(MovimientoAcceso.Entrada, entry.Movimiento);
        Assert.Null(entry.EntradaId);
    }

    [SqlServerFact]
    public async Task SqlServer_live_balances_block_and_payment_restores_access()
    {
        using var db = Database();
        for (var i = 0; i < 3; i++)
            await BalanceTestData.AddAsync(db, $"invoice-{i}", client: "test-card", type: $"type-{i}");
        async Task<ResultadoRegistroAcceso> Enter()
        {
            using var context = Database();
            return await new RegistroAccesoService(context, new AccesoService(context)).CarnetAsync("test-card", _porter, null);
        }
        Assert.Equal("MEMBERSHIP_BALANCE_BLOCKED", (await Enter()).Rechazo.Code);
        Assert.Empty(await db.RegistrosAcceso.ToListAsync());
        await BalanceTestData.PayAsync(db, "invoice-0", 0);
        Assert.Null((await Enter()).Rechazo);
        Assert.Single(await db.RegistrosAcceso.ToListAsync());
        Assert.Equal(EstatusMembresia.Activa, (await db.Socios.SingleAsync()).EstatusMembresia);
    }

    [SqlServerFact]
    public async Task SqlServer_application_lock_protects_last_guest_slot()
    {
        using var db = Database();
        var invitations = Enumerable.Range(0, 3).Select(_ => new InvitacionDeSocio
            { SocioId = 1, NumeroCarnet = "test-card", NumeroIdentidad = "guest-test" }).ToArray();
        db.AddRange(invitations);
        await db.SaveChangesAsync();
        async Task<ResultadoRegistroAcceso> Enter(Guid id)
        {
            using var context = Database();
            return await new RegistroAccesoService(context, new AccesoService(context)).InvitadoAsync(id, _porter, null);
        }
        Assert.Null((await Enter(invitations[0].Id)).Rechazo);
        var results = await Task.WhenAll(Enter(invitations[1].Id), Enter(invitations[2].Id));
        Assert.Single(results.Where(x => x.Rechazo == null));
        Assert.Equal("GUEST_MONTHLY_LIMIT_REACHED", Assert.Single(results.Where(x => x.Rechazo != null)).Rechazo.Code);
        Assert.Equal(2, await db.RegistrosAcceso.CountAsync());
        Assert.Equal(2, (await db.VisitasInvitado.SingleAsync()).Cantidad);
    }

    [SqlServerFact]
    public async Task SqlServer_migration_is_additive_and_can_be_applied_twice()
    {
        using var db = Database();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE [RegistroAcceso]");
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE [__EFMigrationsHistory] ([MigrationId] nvarchar(150) NOT NULL PRIMARY KEY, [ProductVersion] nvarchar(32) NOT NULL)");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO [__EFMigrationsHistory] VALUES (N'20230616105652_TablaDeCortesias', N'6.0.12')");
        var script = db.GetService<IMigrator>().GenerateScript("20230616105652_TablaDeCortesias",
            "20261103122806_RegistroIndividualAccesos", MigrationsSqlGenerationOptions.Idempotent);
        using var connection = new SqlConnection(_testConnection);
        await connection.OpenAsync();
        for (var pass = 0; pass < 2; pass++)
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                using var command = connection.CreateCommand();
                command.CommandText = batch;
                await command.ExecuteNonQueryAsync();
            }
        Assert.Equal(0, await db.RegistrosAcceso.CountAsync());
        Assert.Equal(1, await db.Socios.CountAsync());
    }

    [SqlServerFact]
    public async Task SqlServer_notification_migration_is_repeatable()
    {
        using var db = Database();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE [NotificacionEvento]");
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE [__EFMigrationsHistory] ([MigrationId] nvarchar(150) NOT NULL PRIMARY KEY, [ProductVersion] nvarchar(32) NOT NULL)");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO [__EFMigrationsHistory] VALUES (N'20261103122806_RegistroIndividualAccesos', N'6.0.12')");
        var script = db.GetService<IMigrator>().GenerateScript("20261103122806_RegistroIndividualAccesos",
            "20261103132313_NotificacionesEventoPersistidas", MigrationsSqlGenerationOptions.Idempotent);
        using var connection = new SqlConnection(_testConnection); await connection.OpenAsync();
        for (var pass = 0; pass < 2; pass++)
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                using var command = connection.CreateCommand(); command.CommandText = batch;
                await command.ExecuteNonQueryAsync();
            }
        Assert.Equal(0, await db.NotificacionesEvento.CountAsync());
        Assert.Equal(1, await db.Socios.CountAsync());
    }

    [SqlServerFact]
    public async Task SqlServer_two_notification_workers_do_not_share_a_recipient_lease()
    {
        using var db = Database();
        (await db.Socios.FindAsync(1L)).Email = "member@example.test";
        var location = new Localidad { Nombre = "Test" }; var facility = new Instalacion { Id = Guid.NewGuid(), LocalidadId = location.Id };
        db.Add(location); db.Add(facility); await db.SaveChangesAsync();
        var mail = new SqlTestMail();
        await new SolicitudEventoService(db, Options.Create(mail.EmailSettings)).CrearAsync(new EventoDeSocio
            { SocioId = 1, InstalacionId = facility.Id });
        using var first = Database(); using var second = Database();
        var running = new ProcesadorNotificacionesEvento(first, mail, NullLogger<ProcesadorNotificacionesEvento>.Instance)
            .ProcesarPendientesAsync();
        await mail.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            await new ProcesadorNotificacionesEvento(second, mail, NullLogger<ProcesadorNotificacionesEvento>.Instance)
                .ProcesarPendientesAsync();
        }
        finally { mail.Release.TrySetResult(true); }
        await running;
        Assert.Equal(2, mail.Calls.Count);
        Assert.All(mail.Calls.Values, count => Assert.Equal(1, count));
        Assert.All(await db.NotificacionesEvento.AsNoTracking().ToListAsync(), row => Assert.Equal(EstadoNotificacionEvento.Enviada, row.Estado));
    }

    private sealed class SqlTestMail : IMyEmailService
    {
        public EmailSettings EmailSettings { get; } = new() { Host = "smtp.example.test", Port = 587, From = "club@example.test" };
        public ConcurrentDictionary<string, int> Calls { get; } = new();
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task SendEmailAsync(string subject, string body, string recipient = null, CancellationToken cancellationToken = default)
        {
            Calls.AddOrUpdate(recipient, 1, (_, count) => count + 1);
            if (recipient == "member@example.test")
            { Started.TrySetResult(true); await Release.Task.WaitAsync(cancellationToken); }
        }
    }

    private ClubManContext Database() => new(new DbContextOptionsBuilder<ClubManContext>().UseSqlServer(_testConnection).Options);

    private async Task MasterCommand(string sql)
    {
        using var connection = new SqlConnection(_masterConnection);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (!_created) return;
        SqlConnection.ClearAllPools();
        await MasterCommand($"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]");
    }
}
