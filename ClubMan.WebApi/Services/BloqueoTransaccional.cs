using System.Data;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ClubMan.WebApi.Services;

internal static class BloqueoTransaccional
{
    public static async Task<bool> TomarAsync(ClubManContext db, string recurso, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return true;
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@recurso";
        parameter.DbType = DbType.String;
        parameter.Size = 255;
        parameter.Value = recurso;
        command.Parameters.Add(parameter);
        command.CommandText = "DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource=@recurso, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000; SELECT @r;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) >= 0;
    }
}
