using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace FloatPixel.Core.Services;

public enum ChatConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Error
}

public sealed record TwitchChatMessage(
    string Id,
    string Author,
    string ColorHex,
    string Text,
    DateTimeOffset Timestamp,
    string Channel);

/// <summary>
/// Anonymous read-only Twitch IRC client (irc.chat.twitch.tv:6667, justinfan)
/// streaming live chat messages via event and bounded ring buffer.
/// </summary>
public sealed partial class TwitchChatService : IDisposable
{
    private const string TwitchIrcHost = "irc.chat.twitch.tv";
    private const int TwitchIrcPort = 6667;

    private static readonly string[] FallbackPalette =
    [
        "#FF6B6B", "#4ECDC4", "#45B7D1", "#96CEB4",
        "#FECA57", "#FF9FF3", "#54A0FF", "#5F27CD",
        "#00D2D3", "#1DD1A1", "#FF9F43", "#EE5A24"
    ];

    [GeneratedRegex("^[a-z0-9_]{1,25}$", RegexOptions.Compiled)]
    private static partial Regex ChannelRegex();

    private readonly int _capacity;
    private readonly object _bufferLock = new();
    private readonly Queue<TwitchChatMessage> _ringBuffer;
    private readonly SemaphoreSlim _connectLock = new(1, 1);

    private TcpClient? _client;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;
    private bool _disposed;

    public TwitchChatService(int maxBufferSize = 100)
    {
        _capacity = Math.Clamp(maxBufferSize, 10, 500);
        _ringBuffer = new Queue<TwitchChatMessage>(_capacity);
    }

    public ChatConnectionState State { get; private set; } = ChatConnectionState.Disconnected;
    public string CurrentChannel { get; private set; } = string.Empty;
    public string? LastError { get; private set; }

    public IReadOnlyList<TwitchChatMessage> Messages
    {
        get
        {
            lock (_bufferLock)
            {
                return _ringBuffer.ToArray();
            }
        }
    }

    public event EventHandler<TwitchChatMessage>? MessageReceived;
    public event EventHandler<ChatConnectionState>? StateChanged;

    public static string NormalizeChannelName(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var trimmed = input.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            uri.Host.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        }
        else if (trimmed.StartsWith("twitch.tv/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["twitch.tv/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        }

        trimmed = trimmed.TrimStart('#', '@').Trim().ToLowerInvariant();
        return trimmed;
    }

    public static bool IsValidChannelName(string? input)
    {
        var normalized = NormalizeChannelName(input);
        return !string.IsNullOrEmpty(normalized) && ChannelRegex().IsMatch(normalized);
    }

    public async Task ConnectAsync(string channel, CancellationToken cancellationToken = default)
    {
        if (_disposed) return;

        var normalized = NormalizeChannelName(channel);
        if (!ChannelRegex().IsMatch(normalized))
        {
            LastError = $"Invalid Twitch channel name: \"{channel}\"";
            SetState(ChatConnectionState.Error);
            return;
        }

        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DisconnectInternalAsync().ConfigureAwait(false);

            CurrentChannel = normalized;
            LastError = null;
            SetState(ChatConnectionState.Connecting);

            var tcp = new TcpClient();
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(TimeSpan.FromSeconds(6));

            await tcp.ConnectAsync(TwitchIrcHost, TwitchIrcPort, connectCts.Token).ConfigureAwait(false);

            var stream = tcp.GetStream();
            var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);

            var nick = $"justinfan{Random.Shared.Next(10000, 999999)}";
            await writer.WriteLineAsync("CAP REQ :twitch.tv/tags twitch.tv/commands").ConfigureAwait(false);
            await writer.WriteLineAsync("PASS SCHMOOPIIE").ConfigureAwait(false);
            await writer.WriteLineAsync($"NICK {nick}").ConfigureAwait(false);
            await writer.WriteLineAsync($"JOIN #{normalized}").ConfigureAwait(false);

            _client = tcp;
            _writer = writer;
            _readCts = new CancellationTokenSource();
            SetState(ChatConnectionState.Connected);

            _readTask = Task.Run(() => ReadLoopAsync(reader, writer, normalized, _readCts.Token));
        }
        catch (OperationCanceledException)
        {
            await DisconnectInternalAsync().ConfigureAwait(false);
            LastError = "Twitch chat connection timed out.";
            SetState(ChatConnectionState.Error);
        }
        catch (Exception ex)
        {
            await DisconnectInternalAsync().ConfigureAwait(false);
            LastError = ex.Message;
            SetState(ChatConnectionState.Error);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _connectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await DisconnectInternalAsync().ConfigureAwait(false);
            CurrentChannel = string.Empty;
            SetState(ChatConnectionState.Disconnected);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public void ClearMessages()
    {
        lock (_bufferLock)
        {
            _ringBuffer.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _readCts?.Cancel(); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _client?.Dispose(); } catch { }
        _readCts?.Dispose();
        _connectLock.Dispose();
    }

    private async Task ReadLoopAsync(StreamReader reader, StreamWriter writer, string channel, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;

                if (line.StartsWith("PING ", StringComparison.Ordinal))
                {
                    var payload = line.Length > 5 ? line[5..] : ":tmi.twitch.tv";
                    try
                    {
                        await writer.WriteLineAsync($"PONG {payload}").ConfigureAwait(false);
                    }
                    catch { break; }
                    continue;
                }

                var msg = TryParsePrivMsg(line, channel);
                if (msg is not null)
                {
                    AppendToRingBuffer(msg);
                    MessageReceived?.Invoke(this, msg);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal disconnect.
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            SetState(ChatConnectionState.Error);
            return;
        }
        finally
        {
            reader.Dispose();
        }

        if (!ct.IsCancellationRequested && State == ChatConnectionState.Connected)
        {
            SetState(ChatConnectionState.Disconnected);
        }
    }

    private void AppendToRingBuffer(TwitchChatMessage msg)
    {
        lock (_bufferLock)
        {
            if (_ringBuffer.Count >= _capacity)
            {
                _ringBuffer.Dequeue();
            }
            _ringBuffer.Enqueue(msg);
        }
    }

    private static TwitchChatMessage? TryParsePrivMsg(string rawLine, string channel)
    {
        if (string.IsNullOrWhiteSpace(rawLine)) return null;

        int idx = 0;
        Dictionary<string, string>? tags = null;

        if (rawLine[0] == '@')
        {
            int spaceAfterTags = rawLine.IndexOf(' ');
            if (spaceAfterTags < 0) return null;

            tags = ParseTags(rawLine[1..spaceAfterTags]);
            idx = spaceAfterTags + 1;
            while (idx < rawLine.Length && rawLine[idx] == ' ') idx++;
        }

        string? prefixNick = null;
        if (idx < rawLine.Length && rawLine[idx] == ':')
        {
            int spaceAfterPrefix = rawLine.IndexOf(' ', idx);
            if (spaceAfterPrefix < 0) return null;

            var prefix = rawLine[(idx + 1)..spaceAfterPrefix];
            int bang = prefix.IndexOf('!');
            prefixNick = bang > 0 ? prefix[..bang] : prefix;
            idx = spaceAfterPrefix + 1;
            while (idx < rawLine.Length && rawLine[idx] == ' ') idx++;
        }

        var rest = idx < rawLine.Length ? rawLine[idx..] : string.Empty;
        if (!rest.StartsWith("PRIVMSG ", StringComparison.Ordinal))
        {
            return null;
        }

        int colonIdx = rest.IndexOf(" :", StringComparison.Ordinal);
        if (colonIdx < 0) return null;

        var text = rest[(colonIdx + 2)..];
        if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal) && text.EndsWith('\u0001'))
        {
            text = text[8..^1];
        }

        string author = (tags is not null && tags.TryGetValue("display-name", out var dn) && !string.IsNullOrWhiteSpace(dn))
            ? dn
            : (!string.IsNullOrWhiteSpace(prefixNick) ? prefixNick : "viewer");

        string colorHex = (tags is not null && tags.TryGetValue("color", out var col) && col.StartsWith('#') && col.Length == 7)
            ? col
            : PickFallbackColor(author);

        string id = (tags is not null && tags.TryGetValue("id", out var msgId) && !string.IsNullOrEmpty(msgId))
            ? msgId
            : Guid.NewGuid().ToString("N");

        return new TwitchChatMessage(id, author, colorHex, text, DateTimeOffset.UtcNow, channel);
    }

    private static Dictionary<string, string> ParseTags(string tagSegment)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in tagSegment.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;

            var key = pair[..eq];
            var val = UnescapeTagValue(pair[(eq + 1)..]);
            dict[key] = val;
        }
        return dict;
    }

    private static string UnescapeTagValue(string raw)
    {
        if (!raw.Contains('\\')) return raw;

        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 1 < raw.Length)
            {
                char next = raw[++i];
                sb.Append(next switch
                {
                    ':' => ';',
                    's' => ' ',
                    '\\' => '\\',
                    'r' => '\r',
                    'n' => '\n',
                    _ => next
                });
            }
            else
            {
                sb.Append(raw[i]);
            }
        }
        return sb.ToString();
    }

    private static string PickFallbackColor(string author)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in author)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return FallbackPalette[hash % FallbackPalette.Length];
        }
    }

    private async Task DisconnectInternalAsync()
    {
        if (_readCts is not null)
        {
            try { _readCts.Cancel(); } catch { }
        }

        if (_writer is not null)
        {
            try { _writer.Dispose(); } catch { }
            _writer = null;
        }

        if (_client is not null)
        {
            try { _client.Close(); } catch { }
            _client.Dispose();
            _client = null;
        }

        if (_readTask is not null)
        {
            try { await _readTask.ConfigureAwait(false); } catch { }
            _readTask = null;
        }

        _readCts?.Dispose();
        _readCts = null;
    }

    private void SetState(ChatConnectionState next)
    {
        if (State == next) return;
        State = next;
        StateChanged?.Invoke(this, next);
    }
}
