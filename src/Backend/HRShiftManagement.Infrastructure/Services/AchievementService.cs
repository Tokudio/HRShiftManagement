using System.Data;
using System.Linq.Expressions;
using HRShiftManagement.Application.DTOs.Achievements;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Services;

public sealed class AchievementService(ApplicationDbContext db, TimeProvider clock, IBadgeImageStore images)
    : IAchievementService
{
    public Task<AchievementPage<BadgeView>> ListBadgesAsync(int page, int size, CancellationToken ct) =>
        ReadPageAsync(BadgeViews(db.Badges.AsNoTracking().OrderBy(b => b.Name).ThenBy(b => b.Id)), page, size, ct);

    public async Task<BadgeView> GetBadgeAsync(Guid id, CancellationToken ct) =>
        await BadgeViews(db.Badges.AsNoTracking().Where(b => b.Id == id)).SingleOrDefaultAsync(ct) ?? throw BadgeNotFound();

    public Task<BadgeView> SaveBadgeAsync(Guid? id, SaveBadgeRequest request, Guid admin, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 120 ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Length > 1000 ||
            request.RewardPoints <= 0 || !images.Exists(request.ImagePath))
            throw new AchievementException(400, "InvalidBadge", "Tên, mô tả, ảnh hoặc điểm thưởng không hợp lệ.");

        return WriteAsync(async () =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var badge = id is { } existing ? await LockBadgeAsync(existing, ct) : new Badge
            {
                Id = Guid.NewGuid(), CreatedAt = now, CreatedBy = admin.ToString()
            };
            badge.Name = request.Name.Trim();
            badge.Description = request.Description.Trim();
            badge.ImagePath = request.ImagePath;
            badge.RewardPoints = request.RewardPoints;
            badge.IsActive = request.IsActive;
            if (id.HasValue)
            {
                badge.UpdatedAt = now;
                badge.UpdatedBy = admin.ToString();
            }
            else db.Badges.Add(badge);
            await db.SaveChangesAsync(ct);
            return await GetBadgeAsync(badge.Id, ct);
        }, ct);
    }

    public Task<BadgeRemoval> RemoveBadgeAsync(Guid id, Guid admin, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var badge = await LockBadgeAsync(id, ct);
            var archived = await db.EmployeeBadges.AnyAsync(a => a.BadgeId == id, ct);
            if (archived)
            {
                badge.IsActive = false;
                badge.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                badge.UpdatedBy = admin.ToString();
            }
            else db.Badges.Remove(badge);
            await db.SaveChangesAsync(ct);
            return new BadgeRemoval(archived);
        }, ct);

    public Task<AwardView> AwardAsync(Guid id, Guid employee, Guid admin, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var badge = await LockBadgeAsync(id, ct);
            if (!badge.IsActive) throw new AchievementException(409, "InactiveBadge", "Huy hiệu đã ngừng hoạt động.");
            if (employee == Guid.Empty || !await EligibleEmployees().AnyAsync(u => u.Id == employee, ct))
                throw new AchievementException(400, "InvalidEmployee", "Hãy chọn nhân viên đang hoạt động.");
            if (await db.EmployeeBadges.AnyAsync(a => a.UserId == employee && a.BadgeId == id, ct))
                throw DuplicateAward();
            var now = clock.GetUtcNow().UtcDateTime;
            var award = new EmployeeBadge
            {
                Id = Guid.NewGuid(), UserId = employee, BadgeId = id,
                BadgeNameSnapshot = badge.Name, BadgeDescriptionSnapshot = badge.Description, BadgeImageSnapshot = badge.ImagePath,
                AwardedPoints = badge.RewardPoints, AwardedAtUtc = now, AwardedByUserId = admin,
                CreatedAt = now, CreatedBy = admin.ToString()
            };
            db.EmployeeBadges.Add(award);
            await db.SaveChangesAsync(ct);
            return ToAward(award);
        }, ct);

    public async Task<AchievementPage<AdminAwardView>> ListAwardsAsync(Guid id, int page, int size, CancellationToken ct)
    {
        if (!await db.Badges.AnyAsync(b => b.Id == id, ct)) throw BadgeNotFound();
        var query = db.EmployeeBadges.AsNoTracking().Where(a => a.BadgeId == id)
            .OrderByDescending(a => a.AwardedAtUtc).ThenByDescending(a => a.Id)
            .Select(a => new AdminAwardView(a.Id, a.UserId, a.User.FullName, a.BadgeNameSnapshot, a.AwardedPoints, a.AwardedAtUtc));
        var result = await ReadPageAsync(query, page, size, ct);
        return result with { Items = result.Items.Select(a => a with { AwardedAtUtc = Utc(a.AwardedAtUtc) }).ToArray() };
    }

    public Task<AchievementPage<EmployeeOption>> FindEmployeesAsync(string? search, int page, int size, CancellationToken ct)
    {
        var term = search?.Trim();
        var users = EligibleEmployees();
        if (!string.IsNullOrEmpty(term)) users = users.Where(u => u.FullName.Contains(term));
        return ReadPageAsync(users.OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Select(u => new EmployeeOption(u.Id, u.FullName)), page, size, ct);
    }

    public async Task<AchievementPage<AwardView>> GetMyAwardsAsync(Guid userId, int page, int size, CancellationToken ct)
    {
        var query = OwnAwards(userId).OrderByDescending(a => a.AwardedAtUtc).ThenByDescending(a => a.Id)
            .Select(AwardProjection);
        var result = await ReadPageAsync(query, page, size, ct);
        return result with { Items = result.Items.Select(a => a with { AwardedAtUtc = Utc(a.AwardedAtUtc) }).ToArray() };
    }

    public async Task<AchievementSummary> GetSummaryAsync(Guid userId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var own = OwnAwards(userId);
        var totals = await own.GroupBy(a => a.UserId).Select(g => new { Points = g.Sum(a => (long)a.AwardedPoints), Count = g.Count() })
            .SingleOrDefaultAsync(ct);
        if (totals is null)
        {
            await transaction.CommitAsync(ct);
            return new AchievementSummary(0, 0, null, null);
        }

        var latest = await own.OrderByDescending(a => a.AwardedAtUtc).ThenByDescending(a => a.Id).Select(AwardProjection)
            .FirstAsync(ct);
        int? rank = await EligibleEmployees().AnyAsync(u => u.Id == userId, ct)
            ? await ScoreQuery().CountAsync(s => s.Points > totals.Points, ct) + 1 : null;
        await transaction.CommitAsync(ct);
        return new AchievementSummary(totals.Points, totals.Count, rank, latest with { AwardedAtUtc = Utc(latest.AwardedAtUtc) });
    }

    public async Task<AchievementPage<LeaderboardRow>> GetLeaderboardAsync(Guid userId, int page, int size, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var scores = ScoreQuery();
        var offset = (page - 1) * size;
        var rows = await scores.OrderByDescending(s => s.Points).ThenBy(s => s.Name).ThenBy(s => s.Id)
            .Skip(offset).Take(size + 1).ToListAsync(ct);
        if (rows.Count == 0)
        {
            await transaction.CommitAsync(ct);
            return new AchievementPage<LeaderboardRow>([], page, false);
        }

        // Hạng đầu trang vẫn đúng khi một nhóm bằng điểm nằm ở cả hai trang.
        var firstPoints = rows[0].Points;
        var rank = page == 1 ? 1 : await scores.CountAsync(s => s.Points > firstPoints, ct) + 1;
        await transaction.CommitAsync(ct);
        var items = new List<LeaderboardRow>();
        for (var i = 0; i < Math.Min(rows.Count, size); i++)
        {
            var row = rows[i];
            if (i > 0 && row.Points != rows[i - 1].Points) rank = offset + i + 1;
            items.Add(new LeaderboardRow(rank, row.Name, row.Points, row.Count, row.Id == userId));
        }

        return new AchievementPage<LeaderboardRow>(items, page, rows.Count > size);
    }

    private IQueryable<User> EligibleEmployees() =>
        db.Users.AsNoTracking().Where(u => u.Role == UserRole.Employee && u.Status == UserStatus.Active);
    private IQueryable<EmployeeBadge> OwnAwards(Guid userId) => db.EmployeeBadges.AsNoTracking().Where(a => a.UserId == userId);
    private IQueryable<BadgeView> BadgeViews(IQueryable<Badge> badges) => badges
        .Select(b => new BadgeView(b.Id, b.Name, b.Description, b.ImagePath, b.RewardPoints, b.IsActive,
            db.EmployeeBadges.Count(a => a.BadgeId == b.Id)));
    private IQueryable<Score> ScoreQuery() => db.EmployeeBadges.AsNoTracking()
        .Where(a => a.User.Role == UserRole.Employee && a.User.Status == UserStatus.Active)
        .GroupBy(a => new { a.UserId, a.User.FullName })
        .Select(g => new Score { Id = g.Key.UserId, Name = g.Key.FullName, Points = g.Sum(a => (long)a.AwardedPoints), Count = g.Count() });

    // Update, archive và award lấy cùng khóa theo Id trước khi đọc snapshot.
    private async Task<Badge> LockBadgeAsync(Guid id, CancellationToken ct)
    {
        var query = db.Database.IsSqlServer()
            ? db.Badges.FromSqlInterpolated($"SELECT * FROM [dbo].[Badges] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}")
            : db.Badges.Where(b => b.Id == id);
        return await query.SingleOrDefaultAsync(ct) ?? throw BadgeNotFound();
    }

    private async Task<T> WriteAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await work();
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateException ex) when (ex.GetBaseException() is SqlException { Number: 2601 or 2627 } sql &&
            sql.Message.Contains("'" + EmployeeBadgeConfiguration.UniqueAward + "'", StringComparison.Ordinal))
        {
            throw DuplicateAward();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex.GetBaseException() is SqlException { Number: 1205 or 1222 or -2 })
        {
            throw new AchievementException(503, "AchievementWriteUnavailable", "Chưa xác định được kết quả. Hãy tải lại dữ liệu để đối chiếu.");
        }
    }

    private static async Task<AchievementPage<T>> ReadPageAsync<T>(IQueryable<T> query, int page, int size, CancellationToken ct)
    {
        var rows = await query.Skip((page - 1) * size).Take(size + 1).ToListAsync(ct);
        return new AchievementPage<T>(rows.Take(size).ToArray(), page, rows.Count > size);
    }

    private static readonly Expression<Func<EmployeeBadge, AwardView>> AwardProjection = a =>
        new AwardView(a.Id, a.BadgeId, a.BadgeNameSnapshot, a.BadgeDescriptionSnapshot, a.BadgeImageSnapshot, a.AwardedPoints, a.AwardedAtUtc);
    private static AwardView ToAward(EmployeeBadge a) =>
        new(a.Id, a.BadgeId, a.BadgeNameSnapshot, a.BadgeDescriptionSnapshot, a.BadgeImageSnapshot, a.AwardedPoints, Utc(a.AwardedAtUtc));
    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    private static AchievementException BadgeNotFound() => new(404, "BadgeNotFound", "Không tìm thấy huy hiệu.");
    private static AchievementException DuplicateAward() => new(409, "DuplicateAward", "Nhân viên đã nhận huy hiệu này.");
    private sealed class Score
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public long Points { get; init; }
        public int Count { get; init; }
    }
}
