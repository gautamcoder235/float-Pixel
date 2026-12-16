using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FloatPixel.Core.Services;

/// <summary>
/// Standalone local HTTP companion server for Float Pixel Deck (no Microsoft Store sign-in required).
/// </summary>
public sealed class DeckServerService : IDisposable
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    public bool IsRunning { get; private set; }
    public string EndpointUrl { get; private set; } = string.Empty;
    public int ListeningPort { get; private set; }

    public event Action<string>? CommandReceived;
    public event Action<string, string, string>? AgentWebhookReceived;
    public event Action<string, string, string, string>? NotificationWebhookReceived;

    public bool Start(int port)
    {
        if (IsRunning && ListeningPort == port) return true;
        if (IsRunning) Stop();

        try
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();

            IsRunning = true;
            ListeningPort = port;
            var lanIp = GetLocalIPv4() ?? "127.0.0.1";
            EndpointUrl = $"http://{lanIp}:{port}/";

            _cts = new CancellationTokenSource();
            _ = Task.Run(() => ListenLoopAsync(_cts.Token));
            return true;
        }
        catch
        {
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        IsRunning = false;
        ListeningPort = 0;
        EndpointUrl = string.Empty;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null && _listener.IsListening)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                var path = ctx.Request.Url?.AbsolutePath ?? "/";

                if (path.Equals("/agent", StringComparison.OrdinalIgnoreCase))
                {
                    string source = ctx.Request.QueryString["source"] ?? "custom";
                    string name = ctx.Request.QueryString["name"] ?? string.Empty;
                    string body = string.Empty;
                    if (ctx.Request.HasEntityBody)
                    {
                        using var reader = new System.IO.StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8);
                        body = await reader.ReadToEndAsync(ct);
                    }
                    AgentWebhookReceived?.Invoke(source, name, body);
                    var ok = Encoding.UTF8.GetBytes("{\"ok\":true}");
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.OutputStream.WriteAsync(ok, ct);
                }
                else if (path.Equals("/notify", StringComparison.OrdinalIgnoreCase))
                {
                    string body = string.Empty;
                    if (ctx.Request.HasEntityBody)
                    {
                        using var reader = new System.IO.StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8);
                        body = await reader.ReadToEndAsync(ct);
                    }
                    ParseNotifyPayload(ctx.Request.QueryString, body, out var app, out var title, out var msg, out var aumid);
                    NotificationWebhookReceived?.Invoke(app, title, msg, aumid);
                    var ok = Encoding.UTF8.GetBytes("{\"ok\":true}");
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.OutputStream.WriteAsync(ok, ct);
                }
                else if (path.StartsWith("/cmd/", StringComparison.OrdinalIgnoreCase))
                {
                    var cmd = path["/cmd/".Length..];
                    CommandReceived?.Invoke(cmd);
                    var ok = Encoding.UTF8.GetBytes("{\"ok\":true}");
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.OutputStream.WriteAsync(ok, ct);
                }
                else
                {
                    var html = Encoding.UTF8.GetBytes(BuildDeckHtml());
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    await ctx.Response.OutputStream.WriteAsync(html, ct);
                }
                ctx.Response.Close();
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private static string BuildDeckHtml() => """
        <!doctype html>
        <html><head><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Float Pixel Deck</title>
        <style>
        body{background:#0b0b0e;color:#f4f4f5;font-family:system-ui;padding:24px;text-align:center}
        h2{margin-bottom:4px} p{color:#a1a1aa;font-size:14px}
        .grid{display:grid;grid-template-columns:1fr 1fr;gap:12px;max-width:360px;margin:24px auto}
        button{background:#1c1c22;color:#fff;border:1px solid #2e2e36;border-radius:16px;padding:18px;font-size:16px;cursor:pointer}
        button:active{background:#22c55e;color:#000}
        </style></head><body>
        <h2>Float Pixel Deck</h2><p>Permanently Free Companion</p>
        <div class="grid">
          <button onclick="send('prev')">⏮ Prev</button>
          <button onclick="send('playpause')">⏯ Play/Pause</button>
          <button onclick="send('next')">⏭ Next</button>
          <button onclick="send('mute')">🔇 Mute</button>
          <button onclick="send('voldown')">🔉 Vol -</button>
          <button onclick="send('volup')">🔊 Vol +</button>
          <button onclick="send('lock')" style="grid-column:span 2">🔒 Lock PC</button>
        </div>
        <script>function send(c){fetch('/cmd/'+c)}</script>
        </body></html>
        """;

    private static string? GetLocalIPv4()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("1.1.1.1", 65530);
            return (socket.LocalEndPoint as IPEndPoint)?.Address.ToString();
        }
        catch { return null; }
    }

    public static void ParseNotifyPayload(
        System.Collections.Specialized.NameValueCollection query,
        string body,
        out string app,
        out string title,
        out string message,
        out string aumid)
    {
        app = query["app"] ?? "Float Pixel";
        title = query["title"] ?? string.Empty;
        message = query["body"] ?? string.Empty;
        aumid = query["aumid"] ?? string.Empty;

        if (string.IsNullOrWhiteSpace(body)) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            if (root.TryGetProperty("app", out var pApp) && pApp.ValueKind == System.Text.Json.JsonValueKind.String)
                app = pApp.GetString() ?? app;
            if (root.TryGetProperty("title", out var pTitle) && pTitle.ValueKind == System.Text.Json.JsonValueKind.String)
                title = pTitle.GetString() ?? title;
            if (root.TryGetProperty("body", out var pBody) && pBody.ValueKind == System.Text.Json.JsonValueKind.String)
                message = pBody.GetString() ?? message;
            if (root.TryGetProperty("aumid", out var pAumid) && pAumid.ValueKind == System.Text.Json.JsonValueKind.String)
                aumid = pAumid.GetString() ?? aumid;
        }
        catch
        {
            if (string.IsNullOrWhiteSpace(message)) message = body.Trim();
        }
    }

    public void Dispose() => Stop();
}
