using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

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
    private readonly HashSet<uint> _seenOsToastIds = new();
    private bool _osListenerInitialized;
    private bool _osListenerAllowed;
    private UserNotificationListener? _listener;

    public IReadOnlyList<AppNotificationItem> Items => _items;

    public AppNotificationItem AddNotice(string appName, string title, string body)
    {
        var item = new AppNotificationItem(
            Guid.NewGuid().ToString("N"),
            appName,
            title,
            body,
            DateTimeOffset.UtcNow);
        InsertItem(item);
        return item;
    }

    public async Task<IReadOnlyList<AppNotificationItem>> PollOsNotificationsAsync()
    {
        var newlyAdded = new List<AppNotificationItem>();

        try
        {
            if (!_osListenerInitialized)
            {
                _osListenerInitialized = true;
                _listener = UserNotificationListener.Current;
                var status = await _listener.RequestAccessAsync();
                _osListenerAllowed = status == UserNotificationListenerAccessStatus.Allowed;
            }

            if (!_osListenerAllowed || _listener is null)
            {
                return newlyAdded;
            }

            var notifications = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            foreach (var n in notifications)
            {
                if (!_seenOsToastIds.Add(n.Id)) continue;

                string appName = string.IsNullOrWhiteSpace(n.AppInfo?.DisplayInfo?.DisplayName)
                    ? "Windows"
                    : n.AppInfo.DisplayInfo.DisplayName;

                string title = string.Empty;
                string body = string.Empty;
                try
                {
                    var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                    if (binding is not null)
                    {
                        var lines = binding.GetTextElements().Select(t => t.Text?.Trim() ?? string.Empty).Where(s => s.Length > 0).ToList();
                        if (lines.Count > 0) title = lines[0];
                        if (lines.Count > 1) body = string.Join(" · ", lines.Skip(1));
                    }
                }
                catch { }

                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body)) continue;

                var item = new AppNotificationItem(
                    $"os_{n.Id}",
                    appName,
                    string.IsNullOrWhiteSpace(title) ? appName : title,
                    body,
                    n.CreationTime);
                InsertItem(item);
                newlyAdded.Add(item);
            }
        }
        catch
        {
            // UserNotificationListener is unavailable or denied in unpackaged/restricted contexts
            _osListenerAllowed = false;
        }

        return newlyAdded;
    }

    private void InsertItem(AppNotificationItem item)
    {
        _items.Insert(0, item);
        if (_items.Count > 50)
        {
            _items.RemoveRange(50, _items.Count - 50);
        }
    }

    public void Clear() => _items.Clear();
}
