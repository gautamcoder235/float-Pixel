using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using FloatPixel.Core.Settings;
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
    private static readonly TimeSpan DuplicateContentCooldown = TimeSpan.FromHours(6);
    private const int MaxPersistedSeenKeys = 200;

    private readonly List<AppNotificationItem> _items = new();
    private readonly HashSet<uint> _seenOsToastIds = new();
    private readonly Dictionary<string, DateTimeOffset> _seenContentTimes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenInstanceKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _appIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _statePath;
    private bool _osListenerInitialized;
    private bool _osListenerAllowed;
    private bool _initialBaselineDone;
    private UserNotificationListener? _listener;

    public NotificationService() : this(Path.Combine(SettingsStore.AppDataDirectory, "seen_os_toasts.json"))
    {
    }

    public NotificationService(string? statePath)
    {
        _statePath = statePath;
        LoadSeenState();
    }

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

    /// <summary>
    /// Evaluates whether an OS toast should be surfaced as a new live notification,
    /// suppressing historical startup backlogs and repeated identical banners (e.g. NVIDIA App refresh toasts).
    /// </summary>
    public bool TryAcceptOsToast(
        uint toastId,
        string appName,
        string title,
        string body,
        DateTimeOffset creationTime,
        DateTimeOffset nowUtc,
        out bool isSilentHistory)
    {
        isSilentHistory = false;
        if (!_seenOsToastIds.Add(toastId))
        {
            return false;
        }

        string instanceKey = $"{appName}|{title}|{body}|{creationTime.UtcTicks}";
        if (_seenInstanceKeys.Contains(instanceKey))
        {
            return false;
        }

        string contentKey = $"{appName}|{title}|{body}";
        if (_seenContentTimes.TryGetValue(contentKey, out var lastSeen) &&
            (nowUtc - lastSeen) < DuplicateContentCooldown)
        {
            _seenInstanceKeys.Add(instanceKey);
            return false;
        }

        _seenInstanceKeys.Add(instanceKey);
        _seenContentTimes[contentKey] = nowUtc;

        // First poll seeds already-sitting Action Center notifications without popping a live HUD banner
        if (!_initialBaselineDone && (nowUtc - creationTime.ToUniversalTime()) > TimeSpan.FromSeconds(15))
        {
            isSilentHistory = true;
        }

        return true;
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
            var nowUtc = DateTimeOffset.UtcNow;
            bool stateDirty = false;

            foreach (var n in notifications)
            {
                string appName = string.IsNullOrWhiteSpace(n.AppInfo?.DisplayInfo?.DisplayName)
                    ? "Windows"
                    : n.AppInfo.DisplayInfo.DisplayName;
                string? appAumid = n.AppInfo?.AppUserModelId;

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

                string resolvedTitle = string.IsNullOrWhiteSpace(title) ? appName : title;
                if (!TryAcceptOsToast(n.Id, appName, resolvedTitle, body, n.CreationTime, nowUtc, out bool isSilentHistory))
                {
                    continue;
                }

                stateDirty = true;
                byte[]? appIconBytes = await TryGetAppLogoBytesAsync(n, appAumid, appName);

                var item = new AppNotificationItem(
                    $"os_{n.Id}",
                    appName,
                    resolvedTitle,
                    body,
                    n.CreationTime,
                    IsRead: isSilentHistory,
                    AppIconBytes: appIconBytes,
                    AppAumid: appAumid);
                InsertItem(item, maxCount);
                if (!isSilentHistory)
                {
                    newlyAdded.Add(item);
                }
            }

            _initialBaselineDone = true;
            if (stateDirty)
            {
                SaveSeenState();
            }
        }
        catch
        {
            // UserNotificationListener is unavailable or denied in unpackaged/restricted contexts
            _osListenerAllowed = false;
        }

        return newlyAdded;
    }

    private void LoadSeenState()
    {
        if (string.IsNullOrWhiteSpace(_statePath) || !File.Exists(_statePath)) return;
        try
        {
            var json = File.ReadAllText(_statePath);
            var dto = JsonSerializer.Deserialize<SeenToastState>(json);
            if (dto is null) return;

            var cutoff = DateTimeOffset.UtcNow.Subtract(TimeSpan.FromDays(7));
            foreach (var inst in dto.Instances)
            {
                if (!string.IsNullOrWhiteSpace(inst)) _seenInstanceKeys.Add(inst);
            }
            foreach (var kv in dto.ContentTimes)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value >= cutoff)
                {
                    _seenContentTimes[kv.Key] = kv.Value;
                }
            }
        }
        catch { }
    }

    private void SaveSeenState()
    {
        if (string.IsNullOrWhiteSpace(_statePath)) return;
        try
        {
            var dir = Path.GetDirectoryName(_statePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            var cutoff = DateTimeOffset.UtcNow.Subtract(TimeSpan.FromDays(7));
            var prunedContent = _seenContentTimes
                .Where(kv => kv.Value >= cutoff)
                .OrderByDescending(kv => kv.Value)
                .Take(MaxPersistedSeenKeys)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

            var dto = new SeenToastState
            {
                Instances = _seenInstanceKeys.TakeLast(MaxPersistedSeenKeys).ToList(),
                ContentTimes = prunedContent
            };
            File.WriteAllText(_statePath, JsonSerializer.Serialize(dto));
        }
        catch { }
    }

    private sealed class SeenToastState
    {
        public List<string> Instances { get; set; } = new();
        public Dictionary<string, DateTimeOffset> ContentTimes { get; set; } = new();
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

        // Packaged / UWP / MSIX AppDisplayInfo logo (try 96 -> 64 -> 48 px);
        // Win32 / PWA icons are resolved via shell:AppsFolder\<AUMID> and Start Menu/Process fallback in UI.
        foreach (int sz in new[] { 96, 64, 48 })
        {
            try
            {
                var logoRef = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(sz, sz));
                if (logoRef is null) continue;

                using var stream = await logoRef.OpenReadAsync();
                if (stream.Size == 0 || stream.Size > 1024 * 1024) continue;

                using var reader = new DataReader(stream.GetInputStreamAt(0));
                uint len = (uint)stream.Size;
                await reader.LoadAsync(len);
                var bytes = new byte[len];
                reader.ReadBytes(bytes);
                _appIconCache[cacheKey] = bytes;
                return bytes;
            }
            catch { }
        }

        return null;
    }

    public void Clear() => _items.Clear();
}
