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

public sealed class MediaSessionService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string? _lastTrackKey;
    private byte[]? _cachedThumbnail;

    public async Task<MediaStateSnapshot> GetCurrentAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is null)
                return new MediaStateSnapshot(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null);

            var props = await session.TryGetMediaPropertiesAsync();
            var info = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            string title = props?.Title ?? string.Empty;
            string artist = props?.Artist ?? string.Empty;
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
            return new MediaStateSnapshot(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null);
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
