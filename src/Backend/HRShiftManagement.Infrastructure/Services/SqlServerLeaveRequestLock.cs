using System.Data;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HRShiftManagement.Infrastructure.Services;

/// <summary>
/// Khóa các thay đổi ảnh hưởng đến khoảng nghỉ của một Employee trong transaction hiện tại.
/// </summary>
public interface ILeaveRequestLock
{
    Task AcquireAsync(Guid userId, CancellationToken ct);
}

public sealed class SqlServerLeaveRequestLock(ApplicationDbContext db) : ILeaveRequestLock
{
    public async Task AcquireAsync(Guid userId, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer())
            throw new NotSupportedException("Khóa Leave Request chỉ hỗ trợ SQL Server.");

        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Cần mở transaction trước khi lấy khóa Leave Request.");

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandTimeout = 10;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = @resourceName,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 5000;
            SELECT @result;
            """;
        var resource = command.CreateParameter();
        resource.ParameterName = "@resourceName";
        resource.DbType = DbType.String;
        resource.Size = 255;
        resource.Value = $"HRShiftManagement:LeaveRequest:{userId:D}";
        command.Parameters.Add(resource);

        object? result;
        try
        {
            result = await command.ExecuteScalarAsync(ct);
        }
        catch (SqlException ex) when (!ct.IsCancellationRequested && ex.Number == -2)
        {
            throw new LeaveRequestTemporarilyUnavailableException("Hết thời gian thực thi lệnh lấy khóa yêu cầu nghỉ phép.");
        }

        ct.ThrowIfCancellationRequested();

        switch (result)
        {
            case 0:
            case 1:
                return;
            case -1:
                throw new LeaveRequestTemporarilyUnavailableException("Hết thời gian chờ khóa yêu cầu nghỉ phép.");
            case -2:
                throw new LeaveRequestTemporarilyUnavailableException("SQL Server đã hủy thao tác lấy khóa yêu cầu nghỉ phép.");
            case -3:
                throw new LeaveRequestTemporarilyUnavailableException("Yêu cầu nghỉ phép gặp deadlock khi lấy khóa.");
            default:
                throw new InvalidOperationException("SQL Server trả mã lấy khóa Leave Request không hợp lệ.");
        }
    }
}
