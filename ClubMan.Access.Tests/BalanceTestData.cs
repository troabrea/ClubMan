using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.Access.Tests;

internal static class BalanceTestData
{
    public static void Create(ClubManContext db)
    {
        db.Database.ExecuteSqlRaw(@"CREATE TABLE [TestFacturas] (
            [IdInterno] nvarchar(100) NOT NULL, [Cliente] nvarchar(100) NOT NULL,
            [RncCedula] nvarchar(100), [Nombre] nvarchar(100), [Documento] nvarchar(100),
            [TipoDocumento] nvarchar(100), [Fecha] datetime2 NOT NULL,
            [Monto] decimal(18,4) NOT NULL, [Balance] decimal(18,4) NOT NULL)");
        db.Database.ExecuteSqlRaw("CREATE VIEW [Balances] AS SELECT * FROM [TestFacturas]");
    }

    public static Task AddAsync(ClubManContext db, string id, decimal balance = 100, string client = "TEST-1",
        string type = "Factura", DateTime? date = null) => db.Database.ExecuteSqlInterpolatedAsync($@"
        INSERT INTO [TestFacturas] ([IdInterno], [Cliente], [Documento], [TipoDocumento], [Fecha], [Monto], [Balance])
        VALUES ({id}, {client}, {id}, {type}, {date ?? new DateTime(2099, 1, 1)}, {100m}, {balance})");

    public static Task PayAsync(ClubManContext db, string id, decimal remainingBalance) =>
        db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [TestFacturas] SET [Balance] = {remainingBalance} WHERE [IdInterno] = {id}");
}
