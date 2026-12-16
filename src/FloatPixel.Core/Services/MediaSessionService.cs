using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Control;

namespace FloatPixel.Core.Services;

public sealed record MediaStateSnapshot(
    bool HasSession,
    string Title,
    string Artist,
    string SourceApp,
    bool IsPlaying,
    TimeSpan Position,
    TimeSpan Duration,
    byte[]? ThumbnailBytes);

public sealed class MediaSessionService : IDisposable
{
    private readonly object _sync = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _subscribedSession;
    private bool _managerHooked;
    private bool _disposed;
    private string? _lastTrackKey;
    private byte[]? _cachedThumbnail;

    public event EventHandler? MediaChanged;

    public async Task StartListeningAsync()
    {
        if (_disposed) return;
        try
        {
            var mgr = await EnsureManagerAsync().ConfigureAwait(false);
            AttachActiveSession(mgr?.GetCurrentSession());
        }
        catch { }
    }

    public async Task<MediaStateSnapshot> GetCurrentAsync()
    {
        try
        {
            var mgr = await EnsureManagerAsync().ConfigureAwait(false);
            var session = mgr?.GetCurrentSession();
            AttachActiveSession(session);
            if (session is null)
            {
                _lastTrackKey = null;
                _cachedThumbnail = null;
                return new MediaStateSnapshot(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null);
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var info = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            string title = props?.Title ?? string.Empty;
            string artist = props?.Artist ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title))
            {
                _lastTrackKey = null;
                _cachedThumbnail = null;
                return new MediaStateSnapshot(false, string.Empty, string.Empty, session.SourceAppUserModelId ?? string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null);
            }

            string trackKey = $"{title}|{artist}";
            if (!string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal))
            {
                _lastTrackKey = trackKey;
                _cachedThumbnail = await ReadThumbnailAsync(props?.Thumbnail);
            }

            bool isPlaying = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            TimeSpan pos = timeline?.Position ?? TimeSpan.Zero;
            TimeSpan end = timeline?.EndTime ?? TimeSpan.Zero;

            if (isPlaying && timeline is not null && timeline.LastUpdatedTime != DateTimeOffset.MinValue)
            {
                var drift = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
                if (drift > TimeSpan.Zero && drift < TimeSpan.FromMinutes(10))
                {
                    pos += drift;
                }
            }
            if (end > TimeSpan.Zero && pos > end) pos = end;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;

            return new MediaStateSnapshot(
                true,
                title,
                artist,
                session.SourceAppUserModelId ?? string.Empty,
                isPlaying,
                pos,
                end,
                _cachedThumbnail);
        }
        catch
        {
            _lastTrackKey = null;
            _cachedThumbnail = null;
            return new MediaStateSnapshot(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null);
        }
    }

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> EnsureManagerAsync()
    {
        if (_manager is not null) return _manager;
        var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        lock (_sync)
        {
            _manager ??= mgr;
            if (_manager is not null && !_managerHooked && !_disposed)
            {
                _managerHooked = true;
                _manager.CurrentSessionChanged += OnManagerSessionChanged;
                _manager.SessionsChanged += OnManagerSessionChanged;
            }
        }
        return _manager;
    }

    private void AttachActiveSession(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_subscribedSession, session)) return;

            if (_subscribedSession is not null)
            {
                try
                {
                    _subscribedSession.PlaybackInfoChanged -= OnSessionPlaybackChanged;
                    _subscribedSession.MediaPropertiesChanged -= OnSessionPropertiesChanged;
                    _subscribedSession.TimelinePropertiesChanged -= OnSessionTimelineChanged;
                }
                catch { }
            }

            _subscribedSession = session;
            if (_subscribedSession is not null && !_disposed)
            {
                try
                {
                    _subscribedSession.PlaybackInfoChanged += OnSessionPlaybackChanged;
                    _subscribedSession.MediaPropertiesChanged += OnSessionPropertiesChanged;
                    _subscribedSession.TimelinePropertiesChanged += OnSessionTimelineChanged;
                }
                catch { }
            }
        }
    }

    private void OnManagerSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        try
        {
            AttachActiveSession(sender.GetCurrentSession());
        }
        catch { }
        MediaChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        => MediaChanged?.Invoke(this, EventArgs.Empty);

    private void OnSessionPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        _lastTrackKey = null; // Force fresh artwork/metadata read when track properties change
        MediaChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
        => MediaChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribedSession is not null)
            {
                try
                {
                    _subscribedSession.PlaybackInfoChanged -= OnSessionPlaybackChanged;
                    _subscribedSession.MediaPropertiesChanged -= OnSessionPropertiesChanged;
                    _subscribedSession.TimelinePropertiesChanged -= OnSessionTimelineChanged;
                }
                catch { }
                _subscribedSession = null;
            }
            if (_manager is not null && _managerHooked)
            {
                try
                {
                    _manager.CurrentSessionChanged -= OnManagerSessionChanged;
                    _manager.SessionsChanged -= OnManagerSessionChanged;
                }
                catch { }
                _managerHooked = false;
            }
        }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef is null) return null;
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            var size = (uint)Math.Min(stream.Size, 2 * 1024 * 1024);
            if (size == 0) return null;
            var buffer = new Windows.Storage.Streams.Buffer(size);
            await stream.ReadAsync(buffer, size, Windows.Storage.Streams.InputStreamOptions.None);
            return buffer.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = await GetActiveSessionAsync();
        if (session is not null) await session.TryTogglePlayPauseAsync();
    }

    public async Task NextTrackAsync()
    {
        var session = await GetActiveSessionAsync();
        if (session is not null) await session.TrySkipNextAsync();
    }

    public async Task PreviousTrackAsync()
    {
        var session = await GetActiveSessionAsync();
        if (session is not null) await session.TrySkipPreviousAsync();
    }

    public async Task<bool> SeekAsync(TimeSpan position)
    {
        var session = await GetActiveSessionAsync().ConfigureAwait(false);
        if (session is null) return false;
        try
        {
            var clamped = position < TimeSpan.Zero ? TimeSpan.Zero : position;
            return await session.TryChangePlaybackPositionAsync(clamped.Ticks);
        }
        catch
        {
            return false;
        }
    }

    private async Task<GlobalSystemMediaTransportControlsSession?> GetActiveSessionAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return _manager?.GetCurrentSession();
        }
        catch
        {
            return null;
        }
    }
}
