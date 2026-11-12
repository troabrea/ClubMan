using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace ClubMan.Access.Tests;

public class AccessMigrationTests
{
    [Fact]
    public void Presence_upgrade_preserves_existing_entries_and_only_extends_access_ledger()
    {
        using var db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>()
            .UseSqlServer("Server=localhost;Database=ClubManDesign;Integrated Security=true;TrustServerCertificate=true").Options);
        var script = db.GetService<IMigrator>().GenerateScript("20261103132313_NotificacionesEventoPersistidas", "20261103160000_SalidasYPresencia");
        Assert.Contains("ALTER TABLE [RegistroAcceso] ADD [Movimiento] int NOT NULL DEFAULT 0", script);
        Assert.Contains("WHERE [EntradaId] IS NOT NULL AND [Movimiento] = 1", script);
        Assert.DoesNotContain("DROP TABLE", script);
        Assert.DoesNotContain("DELETE FROM", script);
        Assert.DoesNotContain("CREATE TABLE", script);
        Assert.DoesNotContain("ALTER TABLE [Socio]", script);
        Assert.DoesNotContain("ALTER TABLE [UsuariosApp]", script);
    }
    [Fact]
    public void SqlServer_upgrade_only_creates_the_access_ledger()
    {
        using var db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>()
            .UseSqlServer("Server=localhost;Database=ClubManDesign;Integrated Security=true;TrustServerCertificate=true").Options);
        var script = db.GetService<IMigrator>().GenerateScript("20230616105652_TablaDeCortesias", "20261103122806_RegistroIndividualAccesos");
        Assert.Contains("CREATE TABLE [RegistroAcceso]", script);
        Assert.Contains("WHERE [ClaveOperacion] IS NOT NULL", script);
        Assert.DoesNotContain("ALTER TABLE [UsuariosApp]", script);
        Assert.DoesNotContain("CREATE TABLE [vw_RegisteredPayments]", script);
        Assert.DoesNotContain("DROP TABLE", script);
        Assert.DoesNotContain("ALTER TABLE [Socio_Embarcaciones]", script);
    }
    [Fact]
    public void SqlServer_notification_upgrade_only_creates_its_queue()
    {
        using var db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>()
            .UseSqlServer("Server=localhost;Database=ClubManDesign;Integrated Security=true;TrustServerCertificate=true").Options);
        var script = db.GetService<IMigrator>().GenerateScript("20261103122806_RegistroIndividualAccesos", "20261103132313_NotificacionesEventoPersistidas");
        Assert.Contains("CREATE TABLE [NotificacionEvento]", script);
        Assert.Contains("CREATE UNIQUE INDEX", script);
        Assert.DoesNotContain("ALTER TABLE [UsuariosApp]", script);
        Assert.DoesNotContain("CREATE TABLE [RegistroAcceso]", script);
        Assert.DoesNotContain("CREATE TABLE [vw_RegisteredPayments]", script);
        Assert.DoesNotContain("DROP TABLE", script);
    }

}
