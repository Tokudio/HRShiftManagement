namespace HRShiftManagement.Infrastructure.Configurations;

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    public bool Enabled { get; set; }
    public string TimeZoneId { get; set; } = "Asia/Ho_Chi_Minh";
}
