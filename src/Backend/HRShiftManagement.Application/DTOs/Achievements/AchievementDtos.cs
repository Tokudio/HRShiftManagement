using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HRShiftManagement.Application.DTOs.Achievements;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBadgeRequest(
    [Required, StringLength(120)] string Name,
    [Required, StringLength(1000)] string Description,
    [Required, StringLength(80)] string ImagePath,
    [Range(1, int.MaxValue)] int RewardPoints,
    bool IsActive);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AwardBadgeRequest(Guid UserId);

public sealed record BadgeView(Guid Id, string Name, string Description, string ImagePath, int RewardPoints,
    bool IsActive, int AwardCount);
public sealed record BadgeRemoval(bool Archived);
public sealed record EmployeeOption(Guid Id, string FullName);
public sealed record AwardView(Guid Id, Guid BadgeId, string Name, string Description, string ImagePath,
    int AwardedPoints, DateTime AwardedAtUtc);
public sealed record AdminAwardView(Guid Id, Guid UserId, string FullName, string BadgeName,
    int AwardedPoints, DateTime AwardedAtUtc);
public sealed record AchievementSummary(long TotalPoints, int BadgeCount, int? Rank, AwardView? LatestBadge);
public sealed record LeaderboardRow(int Rank, string FullName, long TotalPoints, int BadgeCount, bool IsCurrentUser);
public sealed record AchievementPage<T>(IReadOnlyList<T> Items, int Page, bool HasMore);

public sealed class AchievementException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
