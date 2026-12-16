using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatPixel.Core.Services;

public enum LyricsFetchStatus
{
    NotLoaded,
    Loading,
    FoundSynced,
    FoundPlain,
    NotFound,
    NetworkError
}

public sealed record SyncedLyricLine(TimeSpan Timestamp, string Text);

public sealed record LyricsResult(
    LyricsFetchStatus Status,
    string TrackTitle,
    string Artist,
    IReadOnlyList<SyncedLyricLine> SyncedLines,
    IReadOnlyList<string> PlainLines,
    string? RawPlainLyrics,
    string? ErrorMessage = null)
{
    public bool HasLyrics => SyncedLines.Count > 0 || PlainLines.Count > 0;
    public bool IsSynced => SyncedLines.Count > 0;
}

/// <summary>
/// Async lyrics fetcher backed by lrclib.net with in-memory track/artist caching and synced LRC parsing.
/// </summary>
public sealed partial class LyricsService
{
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly ConcurrentDictionary<string, LyricsResult> _cache = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex TimestampRegex();

    [GeneratedRegex(@"^\[offset:([+-]?\d+)\]$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex OffsetRegex();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FloatPixel/1.0 (https://github.com/gautamcoder235/float-Pixel)");
        return client;
    }

    public async Task<LyricsResult> GetLyricsAsync(
        string title,
        string artist,
        TimeSpan? duration = null,
        CancellationToken cancellationToken = default)
    {
        title = (title ?? string.Empty).Trim();
        artist = (artist ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(title))
        {
            return new LyricsResult(
                LyricsFetchStatus.NotFound,
                title,
                artist,
                Array.Empty<SyncedLyricLine>(),
                Array.Empty<string>(),
                null);
        }

        string cacheKey = BuildCacheKey(title, artist);
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        try
        {
            LyricsResult? result = await FetchFromGetEndpointAsync(title, artist, duration, cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                result = await FetchFromSearchEndpointAsync(title, artist, cancellationToken).ConfigureAwait(false);
            }

            result ??= new LyricsResult(
                LyricsFetchStatus.NotFound,
                title,
                artist,
                Array.Empty<SyncedLyricLine>(),
                Array.Empty<string>(),
                null);

            if (result.Status != LyricsFetchStatus.NetworkError)
            {
                _cache[cacheKey] = result;
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LyricsResult(
                LyricsFetchStatus.NetworkError,
                title,
                artist,
                Array.Empty<SyncedLyricLine>(),
                Array.Empty<string>(),
                null,
                ex.Message);
        }
    }

    public string? GetCurrentLine(LyricsResult? lyrics, TimeSpan position)
    {
        if (lyrics is null || lyrics.SyncedLines.Count == 0) return null;

        int index = FindActiveLineIndex(lyrics.SyncedLines, position);
        if (index < 0) return null;

        var text = lyrics.SyncedLines[index].Text;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public (string? PreviousLine, string? CurrentLine, string? NextLine, int CurrentIndex) GetSyncedWindow(
        LyricsResult? lyrics,
        TimeSpan position)
    {
        if (lyrics is null || lyrics.SyncedLines.Count == 0)
        {
            return (null, null, null, -1);
        }

        int idx = FindActiveLineIndex(lyrics.SyncedLines, position);
        if (idx < 0)
        {
            string? first = lyrics.SyncedLines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Text))?.Text;
            return (null, null, first, -1);
        }

        string? prev = null;
        for (int i = idx - 1; i >= 0; i--)
        {
            if (!string.IsNullOrWhiteSpace(lyrics.SyncedLines[i].Text))
            {
                prev = lyrics.SyncedLines[i].Text;
                break;
            }
        }

        string? curr = string.IsNullOrWhiteSpace(lyrics.SyncedLines[idx].Text)
            ? null
            : lyrics.SyncedLines[idx].Text;

        string? next = null;
        for (int i = idx + 1; i < lyrics.SyncedLines.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(lyrics.SyncedLines[i].Text))
            {
                next = lyrics.SyncedLines[i].Text;
                break;
            }
        }

        return (prev, curr, next, idx);
    }

    public void ClearCache() => _cache.Clear();

    public static IReadOnlyList<SyncedLyricLine> ParseLrc(string? lrcContent)
    {
        if (string.IsNullOrWhiteSpace(lrcContent))
        {
            return Array.Empty<SyncedLyricLine>();
        }

        int offsetMs = 0;
        var parsed = new List<SyncedLyricLine>();
        var rawLines = lrcContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in rawLines)
        {
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            var offsetMatch = OffsetRegex().Match(trimmed);
            if (offsetMatch.Success && int.TryParse(offsetMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedOffset))
            {
                offsetMs = parsedOffset;
                continue;
            }

            var matches = TimestampRegex().Matches(trimmed);
            if (matches.Count == 0) continue;

            int lastEnd = matches[^1].Index + matches[^1].Length;
            string lyricText = lastEnd < trimmed.Length ? trimmed[lastEnd..].Trim() : string.Empty;

            foreach (Match m in matches)
            {
                int minutes = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int seconds = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int millis = 0;

                if (m.Groups[3].Success)
                {
                    string frac = m.Groups[3].Value;
                    millis = frac.Length switch
                    {
                        1 => int.Parse(frac, CultureInfo.InvariantCulture) * 100,
                        2 => int.Parse(frac, CultureInfo.InvariantCulture) * 10,
                        _ => int.Parse(frac[..3], CultureInfo.InvariantCulture)
                    };
                }

                var ts = TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(millis + offsetMs);
                if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;

                parsed.Add(new SyncedLyricLine(ts, lyricText));
            }
        }

        parsed.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return parsed;
    }

    private static int FindActiveLineIndex(IReadOnlyList<SyncedLyricLine> lines, TimeSpan position)
    {
        int lo = 0;
        int hi = lines.Count - 1;
        int best = -1;

        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (lines[mid].Timestamp <= position)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return best;
    }

    private static async Task<LyricsResult?> FetchFromGetEndpointAsync(
        string title,
        string artist,
        TimeSpan? duration,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(artist)) return null;

        var url = $"https://lrclib.net/api/get?artist_name={Uri.EscapeDataString(artist)}&track_name={Uri.EscapeDataString(title)}";
        if (duration.HasValue && duration.Value.TotalSeconds >= 2)
        {
            url += $"&duration={(int)Math.Round(duration.Value.TotalSeconds)}";
        }

        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        return ParseTrackJson(doc.RootElement, title, artist);
    }

    private static async Task<LyricsResult?> FetchFromSearchEndpointAsync(
        string title,
        string artist,
        CancellationToken ct)
    {
        var url = string.IsNullOrWhiteSpace(artist)
            ? $"https://lrclib.net/api/search?q={Uri.EscapeDataString(title)}"
            : $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";

        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var parsed = ParseTrackJson(item, title, artist);
            if (parsed is not null && parsed.HasLyrics)
            {
                return parsed;
            }
        }

        return null;
    }

    private static LyricsResult? ParseTrackJson(JsonElement elem, string fallbackTitle, string fallbackArtist)
    {
        if (elem.ValueKind != JsonValueKind.Object) return null;

        string track = elem.TryGetProperty("trackName", out var tn) && tn.ValueKind == JsonValueKind.String
            ? tn.GetString() ?? fallbackTitle
            : fallbackTitle;
        string artist = elem.TryGetProperty("artistName", out var an) && an.ValueKind == JsonValueKind.String
            ? an.GetString() ?? fallbackArtist
            : fallbackArtist;

        string? syncedRaw = elem.TryGetProperty("syncedLyrics", out var sl) && sl.ValueKind == JsonValueKind.String
            ? sl.GetString()
            : null;
        string? plainRaw = elem.TryGetProperty("plainLyrics", out var pl) && pl.ValueKind == JsonValueKind.String
            ? pl.GetString()
            : null;

        var syncedLines = ParseLrc(syncedRaw);
        IReadOnlyList<string> plainLines = !string.IsNullOrWhiteSpace(plainRaw)
            ? plainRaw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .ToArray()
            : syncedLines
                .Select(l => l.Text)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToArray();

        if (syncedLines.Count > 0)
        {
            return new LyricsResult(LyricsFetchStatus.FoundSynced, track, artist, syncedLines, plainLines, plainRaw);
        }

        if (plainLines.Count > 0)
        {
            return new LyricsResult(LyricsFetchStatus.FoundPlain, track, artist, syncedLines, plainLines, plainRaw);
        }

        return new LyricsResult(
            LyricsFetchStatus.NotFound,
            track,
            artist,
            Array.Empty<SyncedLyricLine>(),
            Array.Empty<string>(),
            null);
    }

    private static string BuildCacheKey(string title, string artist) =>
        $"{artist.ToLowerInvariant()}|{title.ToLowerInvariant()}";
}
