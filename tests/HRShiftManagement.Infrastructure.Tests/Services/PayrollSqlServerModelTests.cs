using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class PayrollSqlServerModelTests
{
    [Fact]
    public void SqlServerModelEnforcesUniquenessMoneyScaleAndNoCascade()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=tcp:127.0.0.1,1;Database=PayrollOfflineDesign;Integrated Security=True").Options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var header = model.FindEntityType(typeof(Payroll))!;
        var item = model.FindEntityType(typeof(PayrollItem))!;
        var shiftEntry = model.FindEntityType(typeof(PayrollShiftEntry))!;
        Assert.Contains(header.GetIndexes(), i => !i.IsUnique &&
            i.Properties.Select(p => p.Name).SequenceEqual(new[] { "FromDate", "ToDate", "ConfirmedAtUtc" }));
        Assert.Contains(item.GetIndexes(), i => i.IsUnique &&
            i.Properties.Select(p => p.Name).SequenceEqual(new[] { "PayrollId", "UserId" }));
        Assert.Contains(shiftEntry.GetIndexes(), i => i.IsUnique &&
            i.Properties.Select(p => p.Name).SequenceEqual(new[] { "OriginalShiftAssignmentId" }));
        Assert.Equal(0, header.FindProperty("TotalAmount")!.GetScale());
        Assert.Equal(2, item.FindProperty("HourlyRateSnapshot")!.GetScale());
        Assert.True(item.FindProperty("HourlyRateSnapshot")!.IsNullable);
        Assert.All(header.GetForeignKeys().Concat(item.GetForeignKeys()).Concat(shiftEntry.GetForeignKeys()),
            fk => Assert.Equal(DeleteBehavior.NoAction, fk.DeleteBehavior));
        Assert.Contains(item.GetCheckConstraints(), c => c.Name == "CK_PayrollItems_Rate");
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
