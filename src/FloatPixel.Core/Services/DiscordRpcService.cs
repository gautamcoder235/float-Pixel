using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FloatPixel.Core.Settings;

namespace FloatPixel.Core.Services;

public sealed record DiscordVoiceMember(
    string Id,
    string Name,
    bool IsSpeaking = false,
    bool SelfMute = false,
    bool SelfDeaf = false,
    bool LocalMute = false,
    float LocalVolume = 100f);

public sealed record DiscordStateSnapshot(
    bool Connecting,
    bool Connected,
    bool Authenticated,
    bool InVoice,
    string ChannelId,
    string ChannelName,
    string GuildName,
    DateTimeOffset? CallStartedUtc,
    bool SelfMute,
    bool SelfDeaf,
    bool PushToTalk,
    bool NoiseSuppression,
    float InputVolume,
    float OutputVolume,
    string Error,
    IReadOnlyList<DiscordVoiceMember> Members);

/// <summary>
/// Persistent local Discord Desktop RPC IPC client (inspired by OpenPixel's DiscordService),
/// connecting over Windows named pipes (<c>discord-ipc-0..9</c>) with DPAPI-encrypted token storage.
/// </summary>
public sealed class DiscordRpcService : IDisposable
{
    public const int CurrentScopeVersion = 2;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(18) };
    private readonly string _tokenStorePath = Path.Combine(SettingsStore.AppDataDirectory, "discord.tokens.dat");
    private readonly object _gate = new();
    private readonly Dictionary<string, TaskCompletionSource<JsonElement>> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _guildNames = new(StringComparer.Ordinal);

    private NamedPipeClientStream? _pipe;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _ready;
    private int _nonce;
    private string _subscribedChannelId = string.Empty;

    private string _clientId = string.Empty;
    private string _clientSecret = string.Empty;
    private bool _autoReconnect;

    // Editable mutable fields protected by _gate
    private bool _connecting;
    private bool _connected;
    private bool _authenticated;
    private bool _inVoice;
    private string _channelId = string.Empty;
    private string _channelName = string.Empty;
    private string _guildName = string.Empty;
    private DateTimeOffset? _callStartedUtc;
    private bool _selfMute;
    private bool _selfDeaf;
    private bool _pushToTalk;
    private bool _noiseSuppression;
    private float _inputVolume = 100f;
    private float _outputVolume = 100f;
    private string _error = string.Empty;
    private readonly List<DiscordVoiceMember> _members = new();

    public event EventHandler<DiscordStateSnapshot>? StateChanged;

    public DiscordStateSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new DiscordStateSnapshot(
                _connecting, _connected, _authenticated, _inVoice,
                _channelId, _channelName, _guildName, _callStartedUtc,
                _selfMute, _selfDeaf, _pushToTalk, _noiseSuppression,
                _inputVolume, _outputVolume, _error,
                _members.ToList());
        }
    }

    public void AutoConnectIfConfigured(NotchSettings settings)
    {
        if (!settings.DiscordAutoConnect || string.IsNullOrWhiteSpace(settings.DiscordClientId))
        {
            return;
        }
        var (access, refresh) = LoadTokens();
        if (string.IsNullOrWhiteSpace(access) && string.IsNullOrWhiteSpace(refresh))
        {
            return;
        }
        Connect(settings.DiscordClientId, settings.DiscordClientSecret, settings, userInitiated: false);
    }

    public void Connect(string clientId, string clientSecret, NotchSettings settings, bool userInitiated = true)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            lock (_gate)
            {
                _error = "Set your Discord application Client ID first.";
            }
            EmitState();
            return;
        }

        Disconnect(disableAutoConnect: false, settings);
        _clientId = clientId.Trim();
        _clientSecret = clientSecret?.Trim() ?? string.Empty;
        _autoReconnect = true;
        if (settings is not null)
        {
            settings.DiscordClientId = _clientId;
            settings.DiscordClientSecret = _clientSecret;
            settings.DiscordAutoConnect = true;
            SettingsStore.Save(settings);
        }

        lock (_gate)
        {
            _connecting = true;
            _connected = false;
            _authenticated = false;
            _inVoice = false;
            _error = string.Empty;
            _members.Clear();
        }
        EmitState();

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => RunSupervisorAsync(userInitiated, token), token);
    }

    public void Disconnect(bool disableAutoConnect = true, NotchSettings? settings = null)
    {
        _autoReconnect = false;
        if (disableAutoConnect && settings is not null)
        {
            settings.DiscordAutoConnect = false;
            SettingsStore.Save(settings);
        }

        try { _cts?.Cancel(); } catch { }
        ClosePipe();
        lock (_gate)
        {
            _connecting = false;
            _connected = false;
            _authenticated = false;
            _inVoice = false;
            _channelId = string.Empty;
            _channelName = string.Empty;
            _guildName = string.Empty;
            _callStartedUtc = null;
            _error = string.Empty;
            _members.Clear();
        }
        EmitState();
    }

    public void ToggleMute()
    {
        bool nextMute, curDeaf;
        lock (_gate)
        {
            nextMute = !_selfMute;
            curDeaf = _selfDeaf;
        }
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { mute = nextMute, deaf = curDeaf }, payload =>
        {
            lock (_gate) { _selfMute = nextMute; }
            EmitState();
        });
    }

    public void ToggleDeafen()
    {
        bool curMute, nextDeaf;
        lock (_gate)
        {
            curMute = _selfMute;
            nextDeaf = !_selfDeaf;
        }
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { mute = curMute, deaf = nextDeaf }, _ =>
        {
            lock (_gate) { _selfDeaf = nextDeaf; }
            EmitState();
        });
    }

    public void TogglePushToTalk()
    {
        string nextMode;
        bool nextPtt;
        lock (_gate)
        {
            nextPtt = !_pushToTalk;
            nextMode = nextPtt ? "PUSH_TO_TALK" : "VOICE_ACTIVITY";
        }
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { mode = new { type = nextMode } }, _ =>
        {
            lock (_gate) { _pushToTalk = nextPtt; }
            EmitState();
        });
    }

    public void ToggleNoiseSuppression()
    {
        bool next;
        lock (_gate) { next = !_noiseSuppression; }
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { noise_suppression = next }, _ =>
        {
            lock (_gate) { _noiseSuppression = next; }
            EmitState();
        });
    }

    public void AdjustOutputVolume(float delta)
    {
        float next;
        lock (_gate) { next = Math.Clamp(_outputVolume + delta, 0f, 100f); }
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { output = new { volume = next } }, _ =>
        {
            lock (_gate) { _outputVolume = next; }
            EmitState();
        });
    }

    public void AdjustInputVolume(float delta)
    {
        float next;
        lock (_gate) { next = Math.Clamp(_inputVolume + delta, 0f, 100f); }
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { input = new { volume = next } }, _ =>
        {
            lock (_gate) { _inputVolume = next; }
            EmitState();
        });
    }

    public void LeaveVoiceChannel()
    {
        _ = SendCommandAsync("SELECT_VOICE_CHANNEL", new { channel_id = (string?)null }, _ =>
        {
            lock (_gate)
            {
                _inVoice = false;
                _channelId = string.Empty;
                _channelName = string.Empty;
                _callStartedUtc = null;
                _members.Clear();
            }
            EmitState();
        });
    }

    private async Task RunSupervisorAsync(bool userInitiated, CancellationToken ct)
    {
        bool allowPrompt = userInitiated;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                bool ok = await RunSessionOnceAsync(allowPrompt, ct).ConfigureAwait(false);
                allowPrompt = false;
                if (ct.IsCancellationRequested || !_autoReconnect) break;
                await Task.Delay(ok ? 4000 : 8000, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            ClosePipe();
            lock (_gate)
            {
                _connecting = false;
                _connected = false;
                _authenticated = false;
            }
            EmitState();
        }
    }

    private async Task<bool> RunSessionOnceAsync(bool allowInteractiveAuth, CancellationToken ct)
    {
        bool reachedConnected = false;
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            if (!await OpenPipeAsync(ct).ConfigureAwait(false))
            {
                if (allowInteractiveAuth)
                {
                    SetError("Discord desktop is not running or local RPC is disabled.");
                }
                return false;
            }

            _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var readTask = Task.Run(() => ReadLoopAsync(sessionCts.Token), sessionCts.Token);

            await SendFrameAsync(0, new { v = 1, client_id = _clientId }, ct).ConfigureAwait(false);
            var completed = await Task.WhenAny(_ready.Task, Task.Delay(8000, ct)).ConfigureAwait(false);
            if (completed != _ready.Task || !await _ready.Task.ConfigureAwait(false))
            {
                throw new InvalidOperationException("Discord desktop did not respond to IPC handshake.");
            }

            await AuthenticateAsync(allowInteractiveAuth, ct).ConfigureAwait(false);
            lock (_gate)
            {
                _connecting = false;
                _connected = true;
                _authenticated = true;
                _error = string.Empty;
            }
            reachedConnected = true;
            EmitState();

            await TrySubscribeEventsAsync(ct).ConfigureAwait(false);
            await RefreshGuildsAsync(ct).ConfigureAwait(false);
            await RefreshVoiceSettingsAsync(ct).ConfigureAwait(false);
            await RefreshVoiceChannelAsync(ct).ConfigureAwait(false);

            await readTask.ConfigureAwait(false);
            return reachedConnected;
        }
        catch (OperationCanceledException) { return reachedConnected; }
        catch (Exception ex)
        {
            SetError(ex.Message);
            return reachedConnected;
        }
        finally
        {
            sessionCts.Cancel();
            ClosePipe();
        }
    }

    private async Task<bool> OpenPipeAsync(CancellationToken ct)
    {
        for (int i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(250, ct).ConfigureAwait(false);
                if (pipe.IsConnected)
                {
                    _pipe = pipe;
                    return true;
                }
            }
            catch { }
            try { pipe.Dispose(); } catch { }
        }
        return false;
    }

    private async Task AuthenticateAsync(bool allowInteractiveAuth, CancellationToken ct)
    {
        var (cached, refresh) = LoadTokens();
        if (!string.IsNullOrWhiteSpace(cached))
        {
            try
            {
                await RequestAsync("AUTHENTICATE", new { access_token = cached }, 10000, ct).ConfigureAwait(false);
                return;
            }
            catch
            {
                if (!string.IsNullOrWhiteSpace(_clientSecret) && !string.IsNullOrWhiteSpace(refresh))
                {
                    var refreshed = await ExchangeTokenAsync(
                        new Dictionary<string, string>
                        {
                            ["client_id"] = _clientId,
                            ["client_secret"] = _clientSecret,
                            ["grant_type"] = "refresh_token",
                            ["refresh_token"] = refresh
                        }, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(refreshed.AccessToken))
                    {
                        await RequestAsync("AUTHENTICATE", new { access_token = refreshed.AccessToken }, 10000, ct).ConfigureAwait(false);
                        SaveTokens(refreshed.AccessToken, refreshed.RefreshToken ?? refresh);
                        return;
                    }
                }
                ClearTokens();
            }
        }

        if (!allowInteractiveAuth)
        {
            throw new InvalidOperationException("Discord token expired. Click Connect once to re-authorize.");
        }

        lock (_gate) { _error = "Approve Float Pixel in your Discord desktop window…"; }
        EmitState();

        var auth = await RequestAsync("AUTHORIZE", new
        {
            client_id = _clientId,
            scopes = new[] { "rpc", "rpc.voice.read", "rpc.voice.write", "guilds" }
        }, 180000, ct).ConfigureAwait(false);

        if (!auth.TryGetProperty("data", out var data) || !data.TryGetProperty("code", out var codeEl))
        {
            throw new InvalidOperationException("Discord did not return an authorization code.");
        }

        string code = codeEl.GetString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_clientSecret))
        {
            throw new InvalidOperationException("Enter your Discord Client Secret to complete OAuth2 authorization.");
        }

        var tokens = await ExchangeTokenAsync(
            new Dictionary<string, string>
            {
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = "http://127.0.0.1"
            }, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(tokens.AccessToken))
        {
            throw new InvalidOperationException("Failed to obtain Discord OAuth2 access token.");
        }

        SaveTokens(tokens.AccessToken, tokens.RefreshToken ?? string.Empty);
        await RequestAsync("AUTHENTICATE", new { access_token = tokens.AccessToken }, 10000, ct).ConfigureAwait(false);
    }

    private async Task TrySubscribeEventsAsync(CancellationToken ct)
    {
        foreach (var evt in new[] { "VOICE_SETTINGS_UPDATE", "VOICE_CHANNEL_SELECT" })
        {
            try { await RequestAsync("SUBSCRIBE", null, 5000, ct, evt).ConfigureAwait(false); } catch { }
        }
    }

    private async Task RefreshGuildsAsync(CancellationToken ct)
    {
        try
        {
            var resp = await RequestAsync("GET_GUILDS", null, 6000, ct).ConfigureAwait(false);
            if (resp.TryGetProperty("data", out var data) && data.TryGetProperty("guilds", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                lock (_gate)
                {
                    _guildNames.Clear();
                    foreach (var g in arr.EnumerateArray())
                    {
                        var id = g.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        var name = g.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                        {
                            _guildNames[id] = name;
                        }
                    }
                }
            }
        }
        catch { }
    }

    private async Task RefreshVoiceSettingsAsync(CancellationToken ct)
    {
        try
        {
            var resp = await RequestAsync("GET_VOICE_SETTINGS", null, 6000, ct).ConfigureAwait(false);
            if (resp.TryGetProperty("data", out var data)) ApplyVoiceSettingsPayload(data);
        }
        catch { }
    }

    private async Task RefreshVoiceChannelAsync(CancellationToken ct)
    {
        try
        {
            var resp = await RequestAsync("GET_SELECTED_VOICE_CHANNEL", null, 6000, ct).ConfigureAwait(false);
            if (resp.TryGetProperty("data", out var data))
            {
                ApplySelectedVoiceChannelPayload(data);
                await EnsureVoiceChannelSubscriptionsAsync(ct).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private async Task EnsureVoiceChannelSubscriptionsAsync(CancellationToken ct)
    {
        string chanId;
        lock (_gate) { chanId = _channelId; }
        if (string.Equals(chanId, _subscribedChannelId, StringComparison.Ordinal)) return;

        if (!string.IsNullOrWhiteSpace(_subscribedChannelId))
        {
            foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP" })
            {
                try { await RequestAsync("UNSUBSCRIBE", new { channel_id = _subscribedChannelId }, 3000, ct, evt).ConfigureAwait(false); } catch { }
            }
        }

        _subscribedChannelId = chanId;
        if (!string.IsNullOrWhiteSpace(chanId))
        {
            foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP" })
            {
                try { await RequestAsync("SUBSCRIBE", new { channel_id = chanId }, 4000, ct, evt).ConfigureAwait(false); } catch { }
            }
        }
    }

    private void ApplyVoiceSettingsPayload(JsonElement data)
    {
        lock (_gate)
        {
            if (data.TryGetProperty("mute", out var m)) _selfMute = m.GetBoolean();
            if (data.TryGetProperty("deaf", out var d)) _selfDeaf = d.GetBoolean();
            if (data.TryGetProperty("noise_suppression", out var ns)) _noiseSuppression = ns.GetBoolean();
            if (data.TryGetProperty("mode", out var mode) && mode.TryGetProperty("type", out var t))
            {
                _pushToTalk = string.Equals(t.GetString(), "PUSH_TO_TALK", StringComparison.OrdinalIgnoreCase);
            }
            if (data.TryGetProperty("input", out var inp) && inp.TryGetProperty("volume", out var iv))
            {
                _inputVolume = (float)iv.GetDouble();
            }
            if (data.TryGetProperty("output", out var outp) && outp.TryGetProperty("volume", out var ov))
            {
                _outputVolume = (float)ov.GetDouble();
            }
        }
        EmitState();
    }

    private void ApplySelectedVoiceChannelPayload(JsonElement data)
    {
        lock (_gate)
        {
            if (data.ValueKind != JsonValueKind.Object)
            {
                _inVoice = false;
                _channelId = string.Empty;
                _channelName = string.Empty;
                _guildName = string.Empty;
                _callStartedUtc = null;
                _members.Clear();
            }
            else
            {
                string id = data.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? string.Empty) : string.Empty;
                if (string.IsNullOrWhiteSpace(id))
                {
                    _inVoice = false;
                    _channelId = string.Empty;
                    _channelName = string.Empty;
                    _guildName = string.Empty;
                    _callStartedUtc = null;
                    _members.Clear();
                }
                else
                {
                    if (!_inVoice || !string.Equals(_channelId, id, StringComparison.Ordinal))
                    {
                        _callStartedUtc = DateTimeOffset.UtcNow;
                    }
                    _inVoice = true;
                    _channelId = id;
                    _channelName = data.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "Voice") : "Voice";
                    string gid = data.TryGetProperty("guild_id", out var gEl) ? (gEl.GetString() ?? string.Empty) : string.Empty;
                    _guildName = (!string.IsNullOrWhiteSpace(gid) && _guildNames.TryGetValue(gid, out var gName)) ? gName : string.Empty;

                    _members.Clear();
                    if (data.TryGetProperty("voice_states", out var states) && states.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var vs in states.EnumerateArray())
                        {
                            var member = ParseVoiceState(vs);
                            if (member is not null) _members.Add(member);
                        }
                    }
                }
            }
        }
        EmitState();
    }

    private static DiscordVoiceMember? ParseVoiceState(JsonElement vs)
    {
        if (!vs.TryGetProperty("user", out var u)) return null;
        string uid = u.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? string.Empty) : string.Empty;
        if (string.IsNullOrWhiteSpace(uid)) return null;

        string name = vs.TryGetProperty("nick", out var nick) && !string.IsNullOrWhiteSpace(nick.GetString())
            ? nick.GetString()!
            : (u.TryGetProperty("global_name", out var gn) && !string.IsNullOrWhiteSpace(gn.GetString())
                ? gn.GetString()!
                : (u.TryGetProperty("username", out var un) ? (un.GetString() ?? "User") : "User"));

        bool mute = vs.TryGetProperty("mute", out var m) && m.ValueKind == JsonValueKind.True;
        bool deaf = vs.TryGetProperty("deaf", out var d) && d.ValueKind == JsonValueKind.True;
        if (vs.TryGetProperty("voice_state", out var inner))
        {
            if (inner.TryGetProperty("self_mute", out var sm)) mute |= sm.ValueKind == JsonValueKind.True;
            if (inner.TryGetProperty("self_deaf", out var sd)) deaf |= sd.ValueKind == JsonValueKind.True;
        }
        return new DiscordVoiceMember(uid, name, IsSpeaking: false, SelfMute: mute, SelfDeaf: deaf);
    }

    private async Task SendCommandAsync(string cmd, object? args, Action<JsonElement>? onSuccess)
    {
        try
        {
            var resp = await RequestAsync(cmd, args, 6000, CancellationToken.None).ConfigureAwait(false);
            onSuccess?.Invoke(resp);
        }
        catch (Exception ex) { SetError(ex.Message); }
    }

    private async Task<JsonElement> RequestAsync(string cmd, object? args, int timeoutMs, CancellationToken ct, string? evt = null)
    {
        string nonce = Interlocked.Increment(ref _nonce).ToString();
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pending) { _pending[nonce] = tcs; }

        try
        {
            object payload = evt is null
                ? (args is null ? new { cmd, nonce } : new { cmd, args, nonce })
                : (args is null ? new { cmd, evt, nonce } : new { cmd, evt, args, nonce });

            await SendFrameAsync(1, payload, ct).ConfigureAwait(false);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs, timeoutCts.Token)).ConfigureAwait(false);
            if (completed != tcs.Task) throw new TimeoutException($"Discord IPC command '{cmd}' timed out.");
            var doc = await tcs.Task.ConfigureAwait(false);
            if (doc.TryGetProperty("evt", out var eEl) && string.Equals(eEl.GetString(), "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                string msg = doc.TryGetProperty("data", out var dEl) && dEl.TryGetProperty("message", out var mEl)
                    ? (mEl.GetString() ?? "Discord RPC error")
                    : "Discord RPC error";
                throw new InvalidOperationException(msg);
            }
            return doc;
        }
        finally
        {
            lock (_pending) { _pending.Remove(nonce); }
        }
    }

    private async Task SendFrameAsync(int op, object payload, CancellationToken ct)
    {
        var pipe = _pipe ?? throw new InvalidOperationException("Not connected to Discord pipe.");
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var buf = new byte[8 + jsonBytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0, 4), op);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4, 4), jsonBytes.Length);
        Buffer.BlockCopy(jsonBytes, 0, buf, 8, jsonBytes.Length);
        await pipe.WriteAsync(buf, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var header = new byte[8];
        while (!ct.IsCancellationRequested && _pipe is { IsConnected: true } pipe)
        {
            if (!await ReadExactAsync(pipe, header, ct).ConfigureAwait(false)) break;
            int op = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            int len = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
            if (len <= 0 || len > 4 * 1024 * 1024) break;

            var body = new byte[len];
            if (!await ReadExactAsync(pipe, body, ct).ConfigureAwait(false)) break;

            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement.Clone();

                if (op == 1)
                {
                    if (root.TryGetProperty("evt", out var evtEl) && string.Equals(evtEl.GetString(), "READY", StringComparison.OrdinalIgnoreCase))
                    {
                        _ready?.TrySetResult(true);
                    }

                    string? nonce = root.TryGetProperty("nonce", out var nEl) ? nEl.GetString() : null;
                    if (!string.IsNullOrEmpty(nonce))
                    {
                        TaskCompletionSource<JsonElement>? wait = null;
                        lock (_pending) { _pending.TryGetValue(nonce, out wait); }
                        wait?.TrySetResult(root);
                    }
                    else
                    {
                        HandleDispatchEvent(root);
                    }
                }
            }
            catch { }
        }
    }

    private void HandleDispatchEvent(JsonElement root)
    {
        if (!root.TryGetProperty("evt", out var evtEl)) return;
        string evt = evtEl.GetString() ?? string.Empty;
        if (!root.TryGetProperty("data", out var data)) return;

        switch (evt)
        {
            case "VOICE_SETTINGS_UPDATE":
                ApplyVoiceSettingsPayload(data);
                break;
            case "VOICE_CHANNEL_SELECT":
                _ = Task.Run(() => RefreshVoiceChannelAsync(CancellationToken.None));
                break;
            case "SPEAKING_START":
            case "SPEAKING_STOP":
                string? uid = data.TryGetProperty("user_id", out var uEl) ? uEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(uid))
                {
                    bool speaking = evt == "SPEAKING_START";
                    lock (_gate)
                    {
                        int idx = _members.FindIndex(m => string.Equals(m.Id, uid, StringComparison.Ordinal));
                        if (idx >= 0) _members[idx] = _members[idx] with { IsSpeaking = speaking };
                    }
                    EmitState();
                }
                break;
            case "VOICE_STATE_CREATE":
            case "VOICE_STATE_UPDATE":
            case "VOICE_STATE_DELETE":
                _ = Task.Run(() => RefreshVoiceChannelAsync(CancellationToken.None));
                break;
        }
    }

    private static async Task<bool> ReadExactAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(read), ct).ConfigureAwait(false);
            if (n <= 0) return false;
            read += n;
        }
        return true;
    }

    private static async Task<(string? AccessToken, string? RefreshToken)> ExchangeTokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var resp = await Http.PostAsync("https://discord.com/api/oauth2/token", content, ct).ConfigureAwait(false);
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? acc = root.TryGetProperty("access_token", out var a) ? a.GetString() : null;
            string? refTok = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
            return (acc, refTok);
        }
        catch { return (null, null); }
    }

    private void ClosePipe()
    {
        try { _pipe?.Dispose(); } catch { }
        _pipe = null;
        lock (_pending)
        {
            foreach (var kv in _pending.Values) kv.TrySetCanceled();
            _pending.Clear();
        }
    }

    private void SetError(string msg)
    {
        lock (_gate) { _error = msg; }
        EmitState();
    }

    private void EmitState() => StateChanged?.Invoke(this, GetSnapshot());

    // DPAPI via crypt32.dll (zero NuGet dependencies)
    private void SaveTokens(string access, string refresh)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { access, refresh }));
            var encrypted = ProtectDpapi(plain);
            File.WriteAllBytes(_tokenStorePath, encrypted);
        }
        catch { }
    }

    private (string Access, string Refresh) LoadTokens()
    {
        try
        {
            if (!File.Exists(_tokenStorePath)) return (string.Empty, string.Empty);
            var encrypted = File.ReadAllBytes(_tokenStorePath);
            var plain = UnprotectDpapi(encrypted);
            var pair = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(plain));
            return pair is { Length: >= 2 } ? (pair[0] ?? string.Empty, pair[1] ?? string.Empty) : (string.Empty, string.Empty);
        }
        catch { return (string.Empty, string.Empty); }
    }

    private void ClearTokens()
    {
        try { if (File.Exists(_tokenStorePath)) File.Delete(_tokenStorePath); } catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] ProtectDpapi(byte[] input)
    {
        var inHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            var blobIn = new DATA_BLOB { cbData = input.Length, pbData = inHandle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref blobIn, "FloatPixelDiscord", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out var blobOut))
            {
                return input;
            }
            try
            {
                var res = new byte[blobOut.cbData];
                Marshal.Copy(blobOut.pbData, res, 0, res.Length);
                return res;
            }
            finally { LocalFree(blobOut.pbData); }
        }
        finally { inHandle.Free(); }
    }

    private static byte[] UnprotectDpapi(byte[] input)
    {
        var inHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            var blobIn = new DATA_BLOB { cbData = input.Length, pbData = inHandle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref blobIn, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out var blobOut))
            {
                return [];
            }
            try
            {
                var res = new byte[blobOut.cbData];
                Marshal.Copy(blobOut.pbData, res, 0, res.Length);
                return res;
            }
            finally { LocalFree(blobOut.pbData); }
        }
        finally { inHandle.Free(); }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        ClosePipe();
    }
}
