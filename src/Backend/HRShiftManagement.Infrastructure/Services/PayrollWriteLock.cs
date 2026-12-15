using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HRShiftManagement.Infrastructure.Services;

internal static class PayrollWriteLock
{
    internal static async Task AcquireAsync(ApplicationDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer())
            return;

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandTimeout = 10;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = N'HRShiftManagement:PayrollAndSalaryRate',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result;
            """;
        var result = (int)(await command.ExecuteScalarAsync(ct))!;
        ct.ThrowIfCancellationRequested();
        if (result is -1 or -2 or -3)
            throw TemporarilyUnavailable();
        if (result < 0)
            throw new InvalidOperationException("SQL Server trả mã khóa Payroll không hợp lệ.");
    }

    internal static bool IsTransient(Exception error, CancellationToken ct) =>
        !ct.IsCancellationRequested && error.GetBaseException() is SqlException { Number: 1205 or 1222 or -2 };

    internal static PayrollRuleException TemporarilyUnavailable() =>
        new("PayrollConfirmationTemporarilyUnavailable",
            "Hiện chưa thể hoàn thành thao tác. Hãy tra cứu trạng thái kỳ lương trước khi thử lại.", 503);
}
