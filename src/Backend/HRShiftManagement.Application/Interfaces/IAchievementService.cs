using HRShiftManagement.Application.DTOs.Achievements;

namespace HRShiftManagement.Application.Interfaces;

public interface IAchievementService
{
    Task<AchievementPage<BadgeView>> ListBadgesAsync(int page, int pageSize, CancellationToken ct);
    Task<BadgeView> GetBadgeAsync(Guid id, CancellationToken ct);
    Task<BadgeView> SaveBadgeAsync(Guid? id, SaveBadgeRequest request, Guid admin, CancellationToken ct);
    Task<BadgeRemoval> RemoveBadgeAsync(Guid id, Guid admin, CancellationToken ct);
    Task<AwardView> AwardAsync(Guid id, Guid employee, Guid admin, CancellationToken ct);
    Task<AchievementPage<AdminAwardView>> ListAwardsAsync(Guid id, int page, int pageSize, CancellationToken ct);
    Task<AchievementPage<EmployeeOption>> FindEmployeesAsync(string? search, int page, int pageSize, CancellationToken ct);
    Task<AchievementPage<AwardView>> GetMyAwardsAsync(Guid userId, int page, int pageSize, CancellationToken ct);
    Task<AchievementSummary> GetSummaryAsync(Guid userId, CancellationToken ct);
    Task<AchievementPage<LeaderboardRow>> GetLeaderboardAsync(Guid userId, int page, int pageSize, CancellationToken ct);
}

public interface IBadgeImageStore
{
    bool Exists(string imagePath);
    (Stream Stream, string ContentType)? Open(string imagePath);
    Task<string> SaveAsync(Stream stream, CancellationToken ct);
}
