using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

public sealed class EmployeeBadge : BaseEntity
{
    public Guid UserId { get; init; }
    public User User { get; init; } = null!;
    public Guid BadgeId { get; init; }
    public string BadgeNameSnapshot { get; init; } = string.Empty;
    public string BadgeDescriptionSnapshot { get; init; } = string.Empty;
    public string BadgeImageSnapshot { get; init; } = string.Empty;
    public int AwardedPoints { get; init; }
    public DateTime AwardedAtUtc { get; init; }
    public Guid AwardedByUserId { get; init; }
}
