using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FloatPixel.Core.Services;

public sealed record ObsRecordStatus(
    bool IsConnected,
    bool IsRecording,
    bool IsPaused,
    string Timecode,
    long Bytes,
    string? Error = null);

/// <summary>
/// Lightweight async OBS WebSocket v5 client (ws://127.0.0.1:{port}) using ClientWebSocket.
/// </summary>
public sealed class ObsWebSocketService : IDisposable
{
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement?>> _pending = new(StringComparer.Ordinal);

    private ClientWebSocket? _socket;
    private CancellationTokenSource? _receiveCts;
    private Task? _receiveTask;
    private volatile bool _isIdentified;
    private bool _disposed;

    public bool IsConnected => _isIdentified && _socket?.State == WebSocketState.Open;
    public string? LastError { get; private set; }
    public int ConnectedPort { get; private set; }

    public event EventHandler<ObsRecordStatus>? RecordStatusChanged;

    public async Task<bool> ConnectAsync(int port = 4455, string? password = null, CancellationToken cancellationToken = default)
    {
        if (_disposed) return false;

        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DisconnectInternalAsync().ConfigureAwait(false);
            LastError = null;

            port = Math.Clamp(port, 1, 65535);
            var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(TimeSpan.FromSeconds(4));

            try
            {
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), connectCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ws.Dispose();
                LastError = "OBS connection timed out.";
                return false;
            }
            catch (Exception ex)
            {
                ws.Dispose();
                LastError = ex.Message;
                return false;
            }

            // 1. Wait for Hello (op: 0)
            var helloJson = await ReceiveMessageAsync(ws, connectCts.Token).ConfigureAwait(false);
            if (helloJson is null)
            {
                ws.Dispose();
                LastError = "OBS closed the connection before sending Hello.";
                return false;
            }

            using var helloDoc = JsonDocument.Parse(helloJson);
            var root = helloDoc.RootElement;
            if (!root.TryGetProperty("op", out var opProp) || opProp.GetInt32() != 0 ||
                !root.TryGetProperty("d", out var helloData))
            {
                ws.Dispose();
                LastError = "Unexpected handshake message from OBS.";
                return false;
            }

            int rpcVersion = helloData.TryGetProperty("rpcVersion", out var rpcProp)
                ? rpcProp.GetInt32()
                : 1;

            string? authResponse = null;
            if (helloData.TryGetProperty("authentication", out var authElem) &&
                authElem.ValueKind == JsonValueKind.Object)
            {
                var challenge = authElem.TryGetProperty("challenge", out var ch) ? ch.GetString() : null;
                var salt = authElem.TryGetProperty("salt", out var sa) ? sa.GetString() : null;

                var effectivePassword = password ?? TryReadLocalObsPassword();
                if (!string.IsNullOrEmpty(challenge) && !string.IsNullOrEmpty(salt))
                {
                    authResponse = ComputeObsAuth(effectivePassword ?? string.Empty, salt, challenge);
                }
            }

            // 2. Send Identify (op: 1)
            var identifyPayload = new Dictionary<string, object?>
            {
                ["op"] = 1,
                ["d"] = authResponse is null
                    ? new Dictionary<string, object?>
                    {
                        ["rpcVersion"] = Math.Min(1, rpcVersion),
                        ["eventSubscriptions"] = 64 // Outputs (RecordStateChanged)
                    }
                    : new Dictionary<string, object?>
                    {
                        ["rpcVersion"] = Math.Min(1, rpcVersion),
                        ["authentication"] = authResponse,
                        ["eventSubscriptions"] = 64
                    }
            };

            var identifyBytes = JsonSerializer.SerializeToUtf8Bytes(identifyPayload);
            await ws.SendAsync(identifyBytes, WebSocketMessageType.Text, true, connectCts.Token).ConfigureAwait(false);

            // 3. Wait for Identified (op: 2)
            var identifiedJson = await ReceiveMessageAsync(ws, connectCts.Token).ConfigureAwait(false);
            if (identifiedJson is null)
            {
                var closeDesc = ws.CloseStatusDescription;
                ws.Dispose();
                LastError = string.IsNullOrWhiteSpace(closeDesc)
                    ? "OBS rejected Identify (check password or WebSocket settings)."
                    : $"OBS closed connection: {closeDesc}";
                return false;
            }

            using var identifiedDoc = JsonDocument.Parse(identifiedJson);
            if (!identifiedDoc.RootElement.TryGetProperty("op", out var idOp) || idOp.GetInt32() != 2)
            {
                ws.Dispose();
                LastError = "OBS Identify handshake failed.";
                return false;
            }

            _socket = ws;
            _isIdentified = true;
            ConnectedPort = port;
            _receiveCts = new CancellationTokenSource();
            _receiveTask = Task.Run(() => ReceiveLoopAsync(ws, _receiveCts.Token));
            return true;
        }
        catch (OperationCanceledException)
        {
            LastError = "OBS connection cancelled or timed out.";
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async Task<ObsRecordStatus> GetRecordStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            return new ObsRecordStatus(false, false, false, "00:00:00", 0, LastError ?? "OBS is not connected.");
        }

        try
        {
            var response = await SendRequestAsync("GetRecordStatus", null, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                return new ObsRecordStatus(IsConnected, false, false, "00:00:00", 0, LastError ?? "No response from OBS.");
            }

            return ParseRecordStatusResponse(response.Value);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return new ObsRecordStatus(IsConnected, false, false, "00:00:00", 0, ex.Message);
        }
    }

    public async Task<ObsRecordStatus> ToggleRecordAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            return new ObsRecordStatus(false, false, false, "00:00:00", 0, LastError ?? "OBS is not connected.");
        }

        try
        {
            var response = await SendRequestAsync("ToggleRecord", null, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                return new ObsRecordStatus(IsConnected, false, false, "00:00:00", 0, LastError ?? "ToggleRecord failed.");
            }

            var status = await GetRecordStatusAsync(cancellationToken).ConfigureAwait(false);
            if (!status.IsConnected && response.Value.TryGetProperty("responseData", out var data) &&
                data.TryGetProperty("outputActive", out var activeProp))
            {
                return new ObsRecordStatus(true, activeProp.GetBoolean(), false, "00:00:00", 0);
            }

            return status;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return new ObsRecordStatus(IsConnected, false, false, "00:00:00", 0, ex.Message);
        }
    }

    public async Task DisconnectAsync()
    {
        await _connectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await DisconnectInternalAsync().ConfigureAwait(false);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _receiveCts?.Cancel();
            _socket?.Dispose();
        }
        catch { }
        _receiveCts?.Dispose();
        _connectLock.Dispose();
        _sendLock.Dispose();
        FailAllPending();
    }

    private async Task<JsonElement?> SendRequestAsync(string requestType, object? requestData, CancellationToken cancellationToken)
    {
        var ws = _socket;
        if (ws is null || ws.State != WebSocketState.Open || !_isIdentified) return null;

        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[requestId] = tcs;

        try
        {
            var d = new Dictionary<string, object?>
            {
                ["requestType"] = requestType,
                ["requestId"] = requestId
            };
            if (requestData is not null)
            {
                d["requestData"] = requestData;
            }

            var payload = new Dictionary<string, object?>
            {
                ["op"] = 6,
                ["d"] = d
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
            using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            sendCts.CancelAfter(TimeSpan.FromSeconds(4));

            await _sendLock.WaitAsync(sendCts.Token).ConfigureAwait(false);
            try
            {
                if (ws.State != WebSocketState.Open) return null;
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, sendCts.Token).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            waitCts.CancelAfter(TimeSpan.FromSeconds(4));
            using var reg = waitCts.Token.Register(() => tcs.TrySetResult(null));

            return await tcs.Task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var json = await ReceiveMessageAsync(ws, ct).ConfigureAwait(false);
                if (json is null) break;

                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement.Clone();
                    if (!root.TryGetProperty("op", out var opProp)) continue;

                    int op = opProp.GetInt32();
                    if (op == 7 && root.TryGetProperty("d", out var respData))
                    {
                        if (respData.TryGetProperty("requestId", out var idProp))
                        {
                            var id = idProp.GetString();
                            if (!string.IsNullOrEmpty(id) && _pending.TryRemove(id, out var tcs))
                            {
                                tcs.TrySetResult(respData);
                            }
                        }
                    }
                    else if (op == 5 && root.TryGetProperty("d", out var evtData))
                    {
                        if (evtData.TryGetProperty("eventType", out var et) &&
                            string.Equals(et.GetString(), "RecordStateChanged", StringComparison.Ordinal) &&
                            evtData.TryGetProperty("eventData", out var ed))
                        {
                            bool active = ed.TryGetProperty("outputActive", out var oa) && oa.GetBoolean();
                            string state = ed.TryGetProperty("outputState", out var os) ? os.GetString() ?? string.Empty : string.Empty;
                            bool paused = state.Contains("PAUSED", StringComparison.OrdinalIgnoreCase);
                            RecordStatusChanged?.Invoke(this, new ObsRecordStatus(true, active, paused, "00:00:00", 0));
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            _isIdentified = false;
            FailAllPending();
            RecordStatusChanged?.Invoke(this, new ObsRecordStatus(false, false, false, "00:00:00", 0, LastError));
        }
    }

    private static async Task<string?> ReceiveMessageAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[4096];
        using var ms = new MemoryStream();

        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (result.Count > 0)
            {
                ms.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }
    }

    private ObsRecordStatus ParseRecordStatusResponse(JsonElement respData)
    {
        bool ok = respData.TryGetProperty("requestStatus", out var statusObj) &&
                  statusObj.TryGetProperty("result", out var resProp) &&
                  resProp.GetBoolean();

        if (!ok)
        {
            string? comment = statusObj.TryGetProperty("comment", out var cProp) ? cProp.GetString() : "OBS request failed.";
            return new ObsRecordStatus(IsConnected, false, false, "00:00:00", 0, comment);
        }

        if (!respData.TryGetProperty("responseData", out var data))
        {
            return new ObsRecordStatus(true, false, false, "00:00:00", 0);
        }

        bool active = data.TryGetProperty("outputActive", out var oa) && oa.GetBoolean();
        bool paused = data.TryGetProperty("outputPaused", out var op) && op.GetBoolean();
        string timecode = data.TryGetProperty("outputTimecode", out var ot) ? ot.GetString() ?? "00:00:00" : "00:00:00";
        long bytes = data.TryGetProperty("outputBytes", out var ob) ? ob.GetInt64() : 0;

        return new ObsRecordStatus(true, active, paused, timecode, bytes);
    }

    private async Task DisconnectInternalAsync()
    {
        _isIdentified = false;
        FailAllPending();

        if (_receiveCts is not null)
        {
            try { _receiveCts.Cancel(); } catch { }
        }

        if (_socket is not null)
        {
            try
            {
                if (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                    await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", closeCts.Token).ConfigureAwait(false);
                }
            }
            catch { }
            finally
            {
                _socket.Dispose();
                _socket = null;
            }
        }

        if (_receiveTask is not null)
        {
            try { await _receiveTask.ConfigureAwait(false); } catch { }
            _receiveTask = null;
        }

        _receiveCts?.Dispose();
        _receiveCts = null;
    }

    private void FailAllPending()
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetResult(null);
            }
        }
    }

    private static string ComputeObsAuth(string password, string salt, string challenge)
    {
        var secretHash = SHA256.HashData(Encoding.UTF8.GetBytes(password + salt));
        var secretBase64 = Convert.ToBase64String(secretHash);
        var authHash = SHA256.HashData(Encoding.UTF8.GetBytes(secretBase64 + challenge));
        return Convert.ToBase64String(authHash);
    }

    private static string? TryReadLocalObsPassword()
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var configPath = Path.Combine(appData, "obs-studio", "plugin_config", "obs-websocket", "config.json");
            if (!File.Exists(configPath)) return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
            if (doc.RootElement.TryGetProperty("server_password", out var pw))
            {
                return pw.GetString();
            }
        }
        catch { }
        return null;
    }
}
