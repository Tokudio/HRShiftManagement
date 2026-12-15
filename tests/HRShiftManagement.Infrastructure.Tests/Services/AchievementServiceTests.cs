using HRShiftManagement.Application.DTOs.Achievements;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class AchievementServiceTests
{
    [Fact]
    public async Task AwardsPreservePointsAndImageSnapshotsAndKeepTiesAcrossPages()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var db = fixture.Context;
        var admin = CreateUser("Admin", UserRole.Admin);
        var alice = CreateUser("An", UserRole.Employee);
        var bao = CreateUser("Bảo", UserRole.Employee);
        var chi = CreateUser("Chi", UserRole.Employee);
        var locked = CreateUser("Đức", UserRole.Employee);
        db.Users.AddRange(admin, alice, bao, chi, locked);
        await db.SaveChangesAsync();
        var service = new AchievementService(db, TimeProvider.System, new KnownImages());
        var first = await service.SaveBadgeAsync(null, new("Chủ động", "Đi hỗ trợ", "first.png", 100, true), admin.Id, default);
        var second = await service.SaveBadgeAsync(null, new("Chia sẻ", "Hỗ trợ nhóm", "first.png", 50, true), admin.Id, default);
        await service.AwardAsync(first.Id, alice.Id, admin.Id, default);
        await service.AwardAsync(first.Id, bao.Id, admin.Id, default);
        await service.AwardAsync(first.Id, locked.Id, admin.Id, default);
        await service.AwardAsync(second.Id, chi.Id, admin.Id, default);
        locked.Status = UserStatus.Locked;
        await db.SaveChangesAsync();

        var duplicate = await Assert.ThrowsAsync<AchievementException>(() => service.AwardAsync(first.Id, alice.Id, admin.Id, default));
        Assert.Equal("DuplicateAward", duplicate.Code);
        Assert.Equal(3, (await service.GetBadgeAsync(first.Id, default)).AwardCount);
        await service.SaveBadgeAsync(first.Id, new("Tên mới", "Mô tả mới", "second.png", 250, true), admin.Id, default);
        Assert.True((await service.RemoveBadgeAsync(first.Id, admin.Id, default)).Archived);
        Assert.False((await service.GetBadgeAsync(first.Id, default)).IsActive);
        var old = Assert.Single((await service.GetMyAwardsAsync(alice.Id, 1, 10, default)).Items);
        Assert.Equal("Chủ động", old.Name);
        Assert.Equal("first.png", old.ImagePath);
        Assert.Equal(100, old.AwardedPoints);
        Assert.Equal(100, (await service.GetSummaryAsync(locked.Id, default)).TotalPoints);
        Assert.Null((await service.GetSummaryAsync(locked.Id, default)).Rank);
        Assert.Equal(1, (await service.GetSummaryAsync(bao.Id, default)).Rank);
        var nextPage = Assert.Single((await service.GetLeaderboardAsync(bao.Id, 2, 1, default)).Items);
        Assert.Equal(1, nextPage.Rank);
        Assert.True(nextPage.IsCurrentUser);
        Assert.Equal(3, Assert.Single((await service.GetLeaderboardAsync(chi.Id, 3, 1, default)).Items).Rank);
        Assert.Empty((await service.GetLeaderboardAsync(chi.Id, 4, 1, default)).Items);
    }

    [Fact]
    public async Task RejectsInactiveBadgeOrEmployeeAndHardDeletesUnusedBadge()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var admin = CreateUser("Admin", UserRole.Admin);
        var employee = CreateUser("Employee", UserRole.Employee, UserStatus.Locked);
        fixture.Context.Users.AddRange(admin, employee);
        await fixture.Context.SaveChangesAsync();
        var service = new AchievementService(fixture.Context, TimeProvider.System, new KnownImages());
        var badge = await service.SaveBadgeAsync(null, new("Tích cực", "Đóng góp", "first.png", 10, true), admin.Id, default);
        var inactive = await Assert.ThrowsAsync<AchievementException>(() => service.AwardAsync(badge.Id, employee.Id, admin.Id, default));
        Assert.Equal("InvalidEmployee", inactive.Code);
        await service.SaveBadgeAsync(badge.Id, new("Tích cực", "Đóng góp", "first.png", 10, false), admin.Id, default);
        var stopped = await Assert.ThrowsAsync<AchievementException>(() => service.AwardAsync(badge.Id, employee.Id, admin.Id, default));
        Assert.Equal("InactiveBadge", stopped.Code);
        Assert.False((await service.RemoveBadgeAsync(badge.Id, admin.Id, default)).Archived);
        Assert.False(await fixture.Context.Badges.AnyAsync());
        Assert.False(await fixture.Context.EmployeeBadges.AnyAsync());
    }

    private static User CreateUser(string name, UserRole role, UserStatus status = UserStatus.Active) => new()
    {
        Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@test.invalid", FullName = name, Role = role, Status = status,
        PasswordHash = "fixture",
    };

    private sealed class KnownImages : IBadgeImageStore
    {
        public bool Exists(string imagePath) => imagePath is "first.png" or "second.png";
        public (Stream Stream, string ContentType)? Open(string imagePath) => null;
        public Task<string> SaveAsync(Stream stream, CancellationToken ct) => throw new NotSupportedException();
    }
}
