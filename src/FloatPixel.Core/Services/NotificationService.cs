namespace FloatPixel.Core.Services;

public sealed record AppNotificationItem(
    string Id,
    string AppName,
    string Title,
    string Body,
    DateTimeOffset ReceivedAt)
{
    public string TimeLabel => ReceivedAt.LocalDateTime.ToString("HH:mm");
}

public sealed class NotificationService
{
    private readonly List<AppNotificationItem> _items = new();
    public IReadOnlyList<AppNotificationItem> Items => _items;

    public void AddNotice(string appName, string title, string body)
    {
        _items.Insert(0, new AppNotificationItem(
            Guid.NewGuid().ToString("N"),
            appName,
            title,
            body,
            DateTimeOffset.UtcNow));

        if (_items.Count > 50)
        {
            _items.RemoveRange(50, _items.Count - 50);
        }
    }

    public void Clear() => _items.Clear();
}
