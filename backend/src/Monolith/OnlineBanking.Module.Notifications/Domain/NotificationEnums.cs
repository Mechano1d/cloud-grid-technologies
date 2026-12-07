namespace OnlineBanking.Module.Notifications.Domain;

public enum NotificationChannel
{
    Email = 0,
    Sms = 1,
    Push = 2,
    InApp = 3
}

public enum NotificationStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    Skipped = 3
}
