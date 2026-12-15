using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

public sealed class Badge : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ImagePath { get; set; } = string.Empty;
    public int RewardPoints { get; set; }
    public bool IsActive { get; set; }
}
