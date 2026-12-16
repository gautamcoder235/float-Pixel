using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace FloatPixel.Core.Services;

public sealed record AppNotificationItem(
    string Id,
    string AppName,
    string Title,
    string Body,
    DateTimeOffset ReceivedAt,
    bool IsRead = false,
    byte[]? AppIconBytes = null,
    string? AppAumid = null)
{
    public string TimeLabel => ReceivedAt.LocalDateTime.ToString("HH:mm");
}

public sealed class NotificationService
{
    private readonly List<AppNotificationItem> _items = new();
    private readonly HashSet<uint> _seenOsToastIds = new();
    private readonly Dictionary<string, byte[]> _appIconCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _osListenerInitialized;
    private bool _osListenerAllowed;
    private UserNotificationListener? _listener;

    public IReadOnlyList<AppNotificationItem> Items => _items;
    public int UnreadCount => _items.Count(static item => !item.IsRead);

    public AppNotificationItem AddNotice(string appName, string title, string body, int maxCount = 30, string? appAumid = null, byte[]? appIconBytes = null)
    {
        var item = new AppNotificationItem(
            Guid.NewGuid().ToString("N"),
            appName,
            title,
            body,
            DateTimeOffset.UtcNow,
            IsRead: false,
            AppIconBytes: appIconBytes,
            AppAumid: appAumid);
        InsertItem(item, maxCount);
        return item;
    }

    public async Task<IReadOnlyList<AppNotificationItem>> PollOsNotificationsAsync(int maxCount = 30)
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
                string? appAumid = n.AppInfo?.AppUserModelId;
                byte[]? appIconBytes = await TryGetAppLogoBytesAsync(n, appAumid, appName);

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
                    n.CreationTime,
                    IsRead: false,
                    AppIconBytes: appIconBytes,
                    AppAumid: appAumid);
                InsertItem(item, maxCount);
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

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        int index = _items.FindIndex(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        if (index < 0) return false;
        _items.RemoveAt(index);
        return true;
    }

    public void MarkAllRead()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (!_items[i].IsRead)
            {
                _items[i] = _items[i] with { IsRead = true };
            }
        }
    }

    public void TrimToMaxCount(int maxCount)
    {
        int limit = Math.Max(1, maxCount);
        if (_items.Count > limit)
        {
            _items.RemoveRange(limit, _items.Count - limit);
        }
    }

    private void InsertItem(AppNotificationItem item, int maxCount)
    {
        _items.Insert(0, item);
        TrimToMaxCount(maxCount);
    }

    private async Task<byte[]?> TryGetAppLogoBytesAsync(UserNotification n, string? aumid, string appName)
    {
        string cacheKey = !string.IsNullOrWhiteSpace(aumid) ? aumid : appName;
        if (_appIconCache.TryGetValue(cacheKey, out var cached)) return cached;

        try
        {
            var logoRef = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64));
            if (logoRef is null) return null;

            using var stream = await logoRef.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 1024 * 1024) return null;

            using var reader = new DataReader(stream.GetInputStreamAt(0));
            uint len = (uint)stream.Size;
            await reader.LoadAsync(len);
            var bytes = new byte[len];
            reader.ReadBytes(bytes);
            _appIconCache[cacheKey] = bytes;
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    public void Clear() => _items.Clear();
}
