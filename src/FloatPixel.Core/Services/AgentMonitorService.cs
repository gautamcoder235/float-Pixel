using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FloatPixel.Core.Services;

public enum AgentKind
{
    Claude,
    Codex,
    Hermes,
    Antigravity,
    Custom
}

public enum AgentState
{
    Listening,
    Working,
    Waiting,
    Done,
    Error,
    Unknown
}

public enum AgentToolKind
{
    Thinking,
    Editing,
    Reading,
    Command,
    Searching,
    Web,
    Subagent,
    Planning,
    Asking,
    Other
}

public sealed record AgentActivityItem(
    string Name,
    string Status,
    string Workspace,
    string ElapsedLabel,
    IntPtr WindowHwnd = default,
    AgentKind Kind = AgentKind.Custom,
    AgentState State = AgentState.Working,
    AgentToolKind ToolKind = AgentToolKind.Thinking,
    string CurrentAction = "",
    string DetailLine = "",
    int EditedCount = 0,
    int ReadCount = 0,
    int CommandCount = 0,
    int SearchCount = 0,
    int WebCount = 0,
    string SessionId = "",
    string SourceTag = "");

internal sealed class HookSessionRecord
{
    public string SessionId { get; set; } = string.Empty;
    public AgentKind Kind { get; set; } = AgentKind.Custom;
    public string DisplayName { get; set; } = "Agent";
    public string Workspace { get; set; } = string.Empty;
    public AgentState State { get; set; } = AgentState.Working;
    public AgentToolKind ToolKind { get; set; } = AgentToolKind.Thinking;
    public string CurrentAction { get; set; } = "Working";
    public string DetailLine { get; set; } = string.Empty;
    public string TranscriptPath { get; set; } = string.Empty;
    public int EditedCount { get; set; }
    public int ReadCount { get; set; }
    public int CommandCount { get; set; }
    public int SearchCount { get; set; }
    public int WebCount { get; set; }
    public DateTimeOffset StartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastUpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AgentMonitorService
{
    private const string HookMarker = "127.0.0.1:";

    private readonly object _hookGate = new();
    private readonly Dictionary<string, (string DisplayName, DateTimeOffset FirstSeen)> _tracked = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HookSessionRecord> _hookSessions = new(StringComparer.OrdinalIgnoreCase);

    public event Action<AgentActivityItem>? AttentionRequested;
    public event Action<AgentActivityItem>? SessionCompleted;

    private static readonly (string Pattern, string DisplayName, AgentKind Kind, bool RequireWindowTitle)[] ProcessAgents =
    [
        ("antigravity", "Antigravity", AgentKind.Antigravity, true),
        ("cursor", "Cursor", AgentKind.Custom, true),
        ("windsurf", "Windsurf", AgentKind.Custom, true),
        ("claude", "Claude Code", AgentKind.Claude, false),
        ("codex", "Codex CLI", AgentKind.Codex, false),
        ("gemini", "Gemini CLI", AgentKind.Custom, false),
        ("hermes", "Hermes", AgentKind.Hermes, false),
        ("aider", "Aider", AgentKind.Custom, false),
        ("opencode", "OpenCode", AgentKind.Custom, false),
        ("copilot", "Copilot Agent", AgentKind.Custom, false)
    ];

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public static string ClaudeSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    public static string CodexHooksPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "hooks.json");

    public bool IngestWebhookPayload(string source, string customName, string jsonBody, IReadOnlyList<string>? allowedCustomAgents = null)
    {
        AgentKind kind = source?.ToLowerInvariant() switch
        {
            "claude" => AgentKind.Claude,
            "codex" => AgentKind.Codex,
            "hermes" => AgentKind.Hermes,
            "antigravity" => AgentKind.Antigravity,
            _ => AgentKind.Custom
        };

        string displayName = kind switch
        {
            AgentKind.Claude => "Claude Code",
            AgentKind.Codex => "Codex CLI",
            AgentKind.Hermes => "Hermes",
            AgentKind.Antigravity => "Antigravity",
            _ => string.IsNullOrWhiteSpace(customName) ? "Custom agent" : customName.Trim()
        };

        if (kind == AgentKind.Custom &&
            allowedCustomAgents is { Count: > 0 } &&
            !string.IsNullOrWhiteSpace(customName) &&
            !allowedCustomAgents.Any(a => string.Equals(a.Trim(), customName.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        string sessionId = $"{kind}:{displayName}";
        string eventName = string.Empty;
        string toolName = string.Empty;
        string cwd = string.Empty;
        string message = string.Empty;
        string transcriptPath = string.Empty;
        string toolDetail = string.Empty;

        if (!string.IsNullOrWhiteSpace(jsonBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonBody);
                var root = doc.RootElement;
                if (TryStr(root, "session_id", out var sid) || TryStr(root, "sessionId", out sid))
                {
                    if (!string.IsNullOrWhiteSpace(sid)) sessionId = $"{kind}:{sid}";
                }
                _ = TryStr(root, "hook_event_name", out eventName) || TryStr(root, "event", out eventName);
                _ = TryStr(root, "tool_name", out toolName) || TryStr(root, "tool", out toolName);
                _ = TryStr(root, "cwd", out cwd) || TryStr(root, "workspace", out cwd);
                _ = TryStr(root, "transcript_path", out transcriptPath);
                _ = TryStr(root, "message", out message) || TryStr(root, "detail", out message);

                if (root.TryGetProperty("tool_input", out var inputObj) || root.TryGetProperty("args", out inputObj))
                {
                    toolDetail = ExtractToolTarget(inputObj);
                }
                if (string.IsNullOrWhiteSpace(toolDetail))
                {
                    toolDetail = message;
                }
            }
            catch { }
        }

        var now = DateTimeOffset.UtcNow;
        HookSessionRecord snapshot;
        AgentState prevState;
        lock (_hookGate)
        {
            if (!_hookSessions.TryGetValue(sessionId, out var rec))
            {
                rec = new HookSessionRecord
                {
                    SessionId = sessionId,
                    Kind = kind,
                    DisplayName = displayName,
                    Workspace = !string.IsNullOrWhiteSpace(cwd) ? Path.GetFileName(cwd.TrimEnd('\\', '/')) : displayName,
                    StartedUtc = now
                };
                _hookSessions[sessionId] = rec;
            }
            prevState = rec.State;
            rec.LastUpdatedUtc = now;
            if (!string.IsNullOrWhiteSpace(cwd))
            {
                string folder = Path.GetFileName(cwd.TrimEnd('\\', '/'));
                if (!string.IsNullOrWhiteSpace(folder)) rec.Workspace = folder;
            }
            if (!string.IsNullOrWhiteSpace(transcriptPath))
            {
                rec.TranscriptPath = transcriptPath;
            }

            string ev = eventName.Trim();
            if (ev.Equals("SessionEnd", StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AgentState.Done;
                rec.ToolKind = AgentToolKind.Other;
                rec.CurrentAction = "Finished just now";
            }
            else if (ev.Equals("Stop", StringComparison.OrdinalIgnoreCase) || ev.Equals("Done", StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AgentState.Done;
                rec.ToolKind = AgentToolKind.Other;
                rec.CurrentAction = "Ready";
            }
            else if (ev.Equals("Notification", StringComparison.OrdinalIgnoreCase) ||
                     ev.Equals("PermissionRequest", StringComparison.OrdinalIgnoreCase) ||
                     ev.Equals("Waiting", StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AgentState.Waiting;
                rec.ToolKind = AgentToolKind.Asking;
                rec.CurrentAction = string.IsNullOrWhiteSpace(message) ? "Needs you" : Truncate(message, 64);
                rec.DetailLine = toolDetail;
            }
            else if (ev.Equals("Error", StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AgentState.Error;
                rec.ToolKind = AgentToolKind.Other;
                rec.CurrentAction = string.IsNullOrWhiteSpace(message) ? "Stopped with an error" : Truncate(message, 64);
            }
            else if (ev.Equals("PreToolUse", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(toolName))
            {
                rec.State = AgentState.Working;
                var (tKind, actionText) = ClassifyToolAction(toolName, toolDetail);
                rec.ToolKind = tKind;
                rec.CurrentAction = actionText;
                rec.DetailLine = toolDetail;
                IncrementToolCounter(rec, tKind);
            }
            else if (ev.Equals("PostToolUse", StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AgentState.Working;
                rec.ToolKind = AgentToolKind.Thinking;
                rec.CurrentAction = "Thinking…";
            }
            else if (ev.Equals("UserPromptSubmit", StringComparison.OrdinalIgnoreCase) || ev.Equals("SessionStart", StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AgentState.Working;
                rec.ToolKind = AgentToolKind.Thinking;
                rec.CurrentAction = ev.Equals("SessionStart", StringComparison.OrdinalIgnoreCase) ? "Session started" : "Thinking…";
                if (!string.IsNullOrWhiteSpace(message)) rec.DetailLine = Truncate(message, 72);
            }

            snapshot = new HookSessionRecord
            {
                SessionId = rec.SessionId,
                Kind = rec.Kind,
                DisplayName = rec.DisplayName,
                Workspace = rec.Workspace,
                State = rec.State,
                ToolKind = rec.ToolKind,
                CurrentAction = rec.CurrentAction,
                DetailLine = rec.DetailLine,
                TranscriptPath = rec.TranscriptPath,
                EditedCount = rec.EditedCount,
                ReadCount = rec.ReadCount,
                CommandCount = rec.CommandCount,
                SearchCount = rec.SearchCount,
                WebCount = rec.WebCount,
                StartedUtc = rec.StartedUtc,
                LastUpdatedUtc = rec.LastUpdatedUtc
            };
        }

        var activity = ToActivityItem(snapshot, now, IntPtr.Zero, "Hooks");
        if (snapshot.State == AgentState.Waiting && prevState != AgentState.Waiting)
        {
            AttentionRequested?.Invoke(activity);
        }
        else if (snapshot.State == AgentState.Done && prevState == AgentState.Working)
        {
            SessionCompleted?.Invoke(activity);
        }

        return true;
    }

    public bool IsAgentHooksConnected(AgentKind kind)
    {
        try
        {
            string? path = kind switch
            {
                AgentKind.Claude => ClaudeSettingsPath,
                AgentKind.Codex => CodexHooksPath,
                _ => null
            };
            if (path is null || !File.Exists(path)) return false;
            string text = File.ReadAllText(path);
            return text.Contains(HookMarker, StringComparison.OrdinalIgnoreCase) &&
                   text.Contains("/agent?source=", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public (bool Ok, string Message) ConnectAgentHooks(AgentKind kind, int port)
    {
        if (kind == AgentKind.Antigravity)
        {
            return (true, "Antigravity live transcript streaming is built in.");
        }

        string path = kind switch
        {
            AgentKind.Claude => ClaudeSettingsPath,
            AgentKind.Codex => CodexHooksPath,
            _ => throw new NotSupportedException()
        };
        string source = kind == AgentKind.Claude ? "claude" : "codex";

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                string backupPath = path + ".notchpixel-backup";
                if (!File.Exists(backupPath))
                {
                    File.Copy(path, backupPath, overwrite: false);
                }
            }

            JsonObject root;
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path);
                root = JsonNode.Parse(existing) as JsonObject ?? new JsonObject();
            }
            else
            {
                root = new JsonObject();
            }

            var hooksObj = root["hooks"] as JsonObject ?? new JsonObject();
            root["hooks"] = hooksObj;

            string[] events = ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "Notification", "Stop", "SessionEnd"];
            string psCommand = BuildHookShellCommand(source, port);

            foreach (var ev in events)
            {
                var eventArr = hooksObj[ev] as JsonArray ?? new JsonArray();
                hooksObj[ev] = eventArr;

                // Remove older FloatPixel entry if reconnecting on a new port
                for (int i = eventArr.Count - 1; i >= 0; i--)
                {
                    if (eventArr[i]?.ToJsonString().Contains("/agent?source=", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        eventArr.RemoveAt(i);
                    }
                }

                var entry = new JsonObject
                {
                    ["hooks"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "command",
                            ["command"] = psCommand
                        }
                    }
                };
                if (ev is "PreToolUse" or "PostToolUse")
                {
                    entry["matcher"] = "*";
                }
                eventArr.Add(entry);
            }

            var opts = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            File.WriteAllText(path, root.ToJsonString(opts));
            return (true, $"Connected {kind} hooks to 127.0.0.1:{port}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Ok, string Message) DisconnectAgentHooks(AgentKind kind)
    {
        string? path = kind switch
        {
            AgentKind.Claude => ClaudeSettingsPath,
            AgentKind.Codex => CodexHooksPath,
            _ => null
        };
        if (path is null || !File.Exists(path)) return (true, "Disconnected");

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            if (root?["hooks"] is JsonObject hooksObj)
            {
                foreach (var prop in hooksObj.ToList())
                {
                    if (prop.Value is JsonArray arr)
                    {
                        for (int i = arr.Count - 1; i >= 0; i--)
                        {
                            if (arr[i]?.ToJsonString().Contains("/agent?source=", StringComparison.OrdinalIgnoreCase) == true)
                            {
                                arr.RemoveAt(i);
                            }
                        }
                        if (arr.Count == 0) hooksObj.Remove(prop.Key);
                    }
                }
                if (hooksObj.Count == 0) root.Remove("hooks");
                var opts = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                File.WriteAllText(path, root.ToJsonString(opts));
            }
            return (true, $"Disconnected {kind} hooks.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static string BuildCustomAgentSnippet(string customName, int port)
    {
        string safe = Uri.EscapeDataString(string.IsNullOrWhiteSpace(customName) ? "custom" : customName.Trim());
        return $"curl -s -X POST \"http://127.0.0.1:{port}/agent?source=custom&name={safe}\" -H \"Content-Type: application/json\" -d \"{{\\\"event\\\":\\\"PreToolUse\\\",\\\"tool\\\":\\\"Bash\\\",\\\"detail\\\":\\\"Working\\\"}}\"";
    }

    private static string BuildHookShellCommand(string source, int port)
        => $"powershell -NoProfile -NonInteractive -WindowStyle Hidden -Command \"try{{$b=[Console]::In.ReadToEnd();Invoke-RestMethod -Uri 'http://127.0.0.1:{port}/agent?source={source}' -Method Post -Body $b -ContentType 'application/json' -TimeoutSec 1|Out-Null}}catch{{}}\"";

    public IReadOnlyList<AgentActivityItem> PollActiveAgents()
        => PollAgents(out _);

    public IReadOnlyList<AgentActivityItem> PollAgents(out IReadOnlyList<string> completedNames)
    {
        var results = new List<AgentActivityItem>();
        var finished = new List<string>();
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;

        var visibleWindowsByPid = CollectVisibleWindowsByPid();
        var windowByName = new Dictionary<string, (IntPtr Hwnd, string Title)>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        string pname = proc.ProcessName;
                        if (string.IsNullOrWhiteSpace(pname)) continue;
                        visibleWindowsByPid.TryGetValue((uint)proc.Id, out var winInfo);

                        foreach (var (pattern, display, kind, requireTitle) in ProcessAgents)
                        {
                            if (!pname.Contains(pattern, StringComparison.OrdinalIgnoreCase)) continue;
                            if (requireTitle && string.IsNullOrWhiteSpace(winInfo.Title)) continue;
                            if (winInfo.Hwnd != IntPtr.Zero && !windowByName.ContainsKey(display))
                            {
                                windowByName[display] = winInfo;
                            }

                            string trackKey = $"pid:{proc.Id}:{display}";
                            activeKeys.Add(trackKey);
                            if (!_tracked.TryGetValue(trackKey, out var entry))
                            {
                                DateTimeOffset startUtc;
                                try { startUtc = proc.StartTime.ToUniversalTime(); }
                                catch { startUtc = now; }
                                entry = (display, startUtc);
                                _tracked[trackKey] = entry;
                            }
                            break;
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        foreach (var kvp in visibleWindowsByPid)
        {
            string title = kvp.Value.Title;
            string? detected = DetectTitleAgent(title);
            if (detected is not null && !windowByName.ContainsKey(detected))
            {
                windowByName[detected] = kvp.Value;
            }
        }

        // 1. Hook-reported live sessions (kept active up to 20 min, Done shown for 90s)
        var hookCoveredKinds = new HashSet<AgentKind>();
        lock (_hookGate)
        {
            foreach (var kvp in _hookSessions.ToList())
            {
                var rec = kvp.Value;
                var age = now - rec.LastUpdatedUtc;
                if ((rec.State == AgentState.Done && age > TimeSpan.FromMinutes(3)) || age > TimeSpan.FromMinutes(20))
                {
                    _hookSessions.Remove(kvp.Key);
                    continue;
                }

                // Enrich counters/step from transcript_path if available
                if (!string.IsNullOrWhiteSpace(rec.TranscriptPath) && File.Exists(rec.TranscriptPath))
                {
                    EnrichHookRecordFromClaudeJsonl(rec);
                }

                hookCoveredKinds.Add(rec.Kind);
                windowByName.TryGetValue(rec.DisplayName, out var wInfo);
                results.Add(ToActivityItem(rec, now, wInfo.Hwnd, "Hooks"));
            }
        }

        // 2. Live real-time Transcript tailers (Antigravity, Claude Code, Codex CLI)
        ReadLiveTranscriptSessions(results, hookCoveredKinds, windowByName, activeKeys, now);

        // 3. Process/Window fallback sessions if no rich hook or transcript was matched for an open IDE/CLI
        foreach (var kvp in windowByName)
        {
            string display = kvp.Key;
            if (results.Any(r => string.Equals(r.Name, display, StringComparison.OrdinalIgnoreCase))) continue;

            string workspace = ExtractWorkspace(kvp.Value.Title, display);
            AgentKind kind = display switch
            {
                "Antigravity" => AgentKind.Antigravity,
                "Claude Code" => AgentKind.Claude,
                "Codex CLI" => AgentKind.Codex,
                "Hermes" => AgentKind.Hermes,
                _ => AgentKind.Custom
            };
            results.Add(new AgentActivityItem(
                display,
                "Active session",
                workspace,
                "Live",
                kvp.Value.Hwnd,
                kind,
                AgentState.Listening,
                AgentToolKind.Thinking,
                "Listening for agent actions…",
                kvp.Value.Title,
                SourceTag: "Window"));
        }

        foreach (var kvp in _tracked.Where(k => !activeKeys.Contains(k.Key)).ToList())
        {
            finished.Add(kvp.Value.DisplayName);
            _tracked.Remove(kvp.Key);
        }

        completedNames = finished;
        return results
            .OrderBy(r => r.State == AgentState.Waiting ? 0 : r.State == AgentState.Working ? 1 : r.State == AgentState.Error ? 2 : 3)
            .ThenBy(r => r.Name)
            .ToList();
    }

    private void ReadLiveTranscriptSessions(
        List<AgentActivityItem> results,
        HashSet<AgentKind> hookCoveredKinds,
        Dictionary<string, (IntPtr Hwnd, string Title)> windowByName,
        HashSet<string> activeKeys,
        DateTimeOffset now)
    {
        try
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            // Antigravity Brain Transcripts — sort by transcript.jsonl timestamp directly because NTFS parent folder mtimes do not propagate from nested subdirs
            string agRoot = Path.Combine(profile, ".gemini", "antigravity", "brain");
            if (Directory.Exists(agRoot))
            {
                var latestLog = Directory.EnumerateDirectories(agRoot)
                    .Select(dir => new
                    {
                        Dir = dir,
                        LogPath = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl")
                    })
                    .Where(x => File.Exists(x.LogPath))
                    .Select(x => new { x.Dir, File = new FileInfo(x.LogPath) })
                    .OrderByDescending(x => x.File.LastWriteTimeUtc)
                    .FirstOrDefault();

                if (latestLog is not null && DateTime.UtcNow - latestLog.File.LastWriteTimeUtc <= TimeSpan.FromMinutes(10))
                {
                    var parsed = ParseAntigravityTranscriptTail(latestLog.File, now);
                    if (parsed is not null)
                    {
                        string convId = Path.GetFileName(latestLog.Dir);
                        activeKeys.Add($"ag:{convId}");
                        windowByName.TryGetValue("Antigravity", out var wInfo);
                        string ws = parsed.Workspace;
                        if (string.IsNullOrWhiteSpace(ws) && wInfo.Hwnd != IntPtr.Zero)
                        {
                            ws = ExtractWorkspace(wInfo.Title, "Antigravity");
                        }
                        results.Add(parsed with
                        {
                            WindowHwnd = wInfo.Hwnd,
                            Workspace = string.IsNullOrWhiteSpace(ws) ? "Antigravity" : ws,
                            SessionId = convId
                        });
                    }
                }
            }

            // Claude Code Transcripts (supplement even if hooks aren't installed yet)
            if (!hookCoveredKinds.Contains(AgentKind.Claude))
            {
                string claudeRoot = Path.Combine(profile, ".claude", "projects");
                if (Directory.Exists(claudeRoot))
                {
                    var latest = new DirectoryInfo(claudeRoot)
                        .EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (latest is not null && DateTime.UtcNow - latest.LastWriteTimeUtc <= TimeSpan.FromMinutes(10))
                    {
                        var parsed = ParseClaudeTranscriptTail(latest, now);
                        if (parsed is not null)
                        {
                            windowByName.TryGetValue("Claude Code", out var wInfo);
                            results.Add(parsed with { WindowHwnd = wInfo.Hwnd });
                        }
                    }
                }
            }

            // Codex CLI Transcripts
            if (!hookCoveredKinds.Contains(AgentKind.Codex))
            {
                string codexRoot = Path.Combine(profile, ".codex", "sessions");
                if (Directory.Exists(codexRoot))
                {
                    var latest = new DirectoryInfo(codexRoot)
                        .EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (latest is not null && DateTime.UtcNow - latest.LastWriteTimeUtc <= TimeSpan.FromMinutes(10))
                    {
                        var parsed = ParseCodexTranscriptTail(latest, now);
                        if (parsed is not null)
                        {
                            windowByName.TryGetValue("Codex CLI", out var wInfo);
                            results.Add(parsed with { WindowHwnd = wInfo.Hwnd });
                        }
                    }
                }
            }
        }
        catch { }
    }

    private static AgentActivityItem? ParseAntigravityTranscriptTail(FileInfo file, DateTimeOffset now)
    {
        var lines = ReadTailLines(file.FullName, maxBytes: 48 * 1024);
        if (lines.Count == 0) return null;

        int edits = 0, reads = 0, cmds = 0, searches = 0, webs = 0;
        AgentToolKind lastTool = AgentToolKind.Thinking;
        string lastAction = "Thinking…";
        string detailLine = string.Empty;
        string lastStatus = "DONE";
        string lastType = string.Empty;
        string workspace = string.Empty;
        DateTimeOffset lastTs = new(file.LastWriteTimeUtc, TimeSpan.Zero);

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (TryStr(root, "status", out var st)) lastStatus = st;
                if (TryStr(root, "type", out var tp)) lastType = tp;
                if (TryStr(root, "created_at", out var tsStr) && DateTimeOffset.TryParse(tsStr, out var parsedTs))
                {
                    lastTs = parsedTs;
                }

                if (root.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
                {
                    foreach (var call in calls.EnumerateArray())
                    {
                        string tName = TryStr(call, "name", out var n) ? n : string.Empty;
                        string target = string.Empty;
                        if (call.TryGetProperty("args", out var args))
                        {
                            target = ExtractToolTarget(args);
                            if (string.IsNullOrWhiteSpace(workspace) && TryStr(args, "Path", out var fp) && !string.IsNullOrWhiteSpace(fp))
                            {
                                var dirName = Path.GetFileName(Path.GetDirectoryName(fp) ?? string.Empty);
                                if (!string.IsNullOrWhiteSpace(dirName)) workspace = dirName;
                            }
                        }

                        var (tKind, actionText) = ClassifyToolAction(tName, target);
                        lastTool = tKind;
                        lastAction = actionText;
                        detailLine = target;
                        switch (tKind)
                        {
                            case AgentToolKind.Editing: edits++; break;
                            case AgentToolKind.Reading: reads++; break;
                            case AgentToolKind.Command: cmds++; break;
                            case AgentToolKind.Searching: searches++; break;
                            case AgentToolKind.Web: webs++; break;
                        }
                    }
                }
            }
            catch { }
        }

        var age = now - lastTs;
        AgentState state = lastTool == AgentToolKind.Asking
            ? AgentState.Waiting
            : (string.Equals(lastStatus, "RUNNING", StringComparison.OrdinalIgnoreCase) || age < TimeSpan.FromSeconds(28))
                ? AgentState.Working
                : AgentState.Done;

        string statusLabel = state switch
        {
            AgentState.Waiting => "Needs you",
            AgentState.Working => "Working",
            _ => age < TimeSpan.FromSeconds(45) ? "Finished just now" : "Done"
        };

        return new AgentActivityItem(
            "Antigravity",
            statusLabel,
            string.IsNullOrWhiteSpace(workspace) ? "Antigravity" : workspace,
            FormatElapsed(now - new DateTimeOffset(file.CreationTimeUtc, TimeSpan.Zero)),
            Kind: AgentKind.Antigravity,
            State: state,
            ToolKind: lastTool,
            CurrentAction: lastAction,
            DetailLine: detailLine,
            EditedCount: edits,
            ReadCount: reads,
            CommandCount: cmds,
            SearchCount: searches,
            WebCount: webs,
            SourceTag: "Transcript");
    }

    private static AgentActivityItem? ParseClaudeTranscriptTail(FileInfo file, DateTimeOffset now)
    {
        var lines = ReadTailLines(file.FullName, maxBytes: 40 * 1024);
        if (lines.Count == 0) return null;

        int edits = 0, reads = 0, cmds = 0, searches = 0, webs = 0;
        AgentToolKind lastTool = AgentToolKind.Thinking;
        string lastAction = "Working…";
        string detailLine = string.Empty;
        string cwd = Path.GetFileName(Path.GetDirectoryName(file.FullName) ?? "Claude Code");

        foreach (var line in lines)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (TryStr(root, "cwd", out var c) && !string.IsNullOrWhiteSpace(c))
                {
                    cwd = Path.GetFileName(c.TrimEnd('\\', '/'));
                }
                if (root.TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var arr) &&
                    arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var block in arr.EnumerateArray())
                    {
                        if (TryStr(block, "type", out var bt) && bt == "tool_use")
                        {
                            string tName = TryStr(block, "name", out var n) ? n : string.Empty;
                            string target = block.TryGetProperty("input", out var inp) ? ExtractToolTarget(inp) : string.Empty;
                            var (tKind, actionText) = ClassifyToolAction(tName, target);
                            lastTool = tKind;
                            lastAction = actionText;
                            detailLine = target;
                            switch (tKind)
                            {
                                case AgentToolKind.Editing: edits++; break;
                                case AgentToolKind.Reading: reads++; break;
                                case AgentToolKind.Command: cmds++; break;
                                case AgentToolKind.Searching: searches++; break;
                                case AgentToolKind.Web: webs++; break;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        var age = now - new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
        AgentState state = lastTool == AgentToolKind.Asking ? AgentState.Waiting : (age < TimeSpan.FromSeconds(30) ? AgentState.Working : AgentState.Done);
        return new AgentActivityItem(
            "Claude Code",
            state == AgentState.Waiting ? "Needs you" : state == AgentState.Working ? "Working" : "Done",
            cwd,
            FormatElapsed(now - new DateTimeOffset(file.CreationTimeUtc, TimeSpan.Zero)),
            Kind: AgentKind.Claude,
            State: state,
            ToolKind: lastTool,
            CurrentAction: lastAction,
            DetailLine: detailLine,
            EditedCount: edits,
            ReadCount: reads,
            CommandCount: cmds,
            SearchCount: searches,
            WebCount: webs,
            SessionId: Path.GetFileNameWithoutExtension(file.Name),
            SourceTag: "Transcript");
    }

    private static AgentActivityItem? ParseCodexTranscriptTail(FileInfo file, DateTimeOffset now)
    {
        var lines = ReadTailLines(file.FullName, maxBytes: 40 * 1024);
        if (lines.Count == 0) return null;

        int edits = 0, reads = 0, cmds = 0, searches = 0, webs = 0;
        AgentToolKind lastTool = AgentToolKind.Thinking;
        string lastAction = "Working…";
        string detailLine = string.Empty;
        string cwd = "Codex CLI";

        foreach (var line in lines)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("payload", out var payload))
                {
                    if (TryStr(payload, "cwd", out var c) && !string.IsNullOrWhiteSpace(c))
                    {
                        cwd = Path.GetFileName(c.TrimEnd('\\', '/'));
                    }
                    if (TryStr(payload, "type", out var pt) && pt == "function_call")
                    {
                        string tName = TryStr(payload, "name", out var n) ? n : string.Empty;
                        string rawArgs = TryStr(payload, "arguments", out var a) ? a : string.Empty;
                        var (tKind, actionText) = ClassifyToolAction(tName, Truncate(rawArgs, 48));
                        lastTool = tKind;
                        lastAction = actionText;
                        detailLine = Truncate(rawArgs, 56);
                        switch (tKind)
                        {
                            case AgentToolKind.Editing: edits++; break;
                            case AgentToolKind.Reading: reads++; break;
                            case AgentToolKind.Command: cmds++; break;
                            case AgentToolKind.Searching: searches++; break;
                            case AgentToolKind.Web: webs++; break;
                        }
                    }
                }
            }
            catch { }
        }

        var age = now - new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
        AgentState state = age < TimeSpan.FromSeconds(30) ? AgentState.Working : AgentState.Done;
        return new AgentActivityItem(
            "Codex CLI",
            state == AgentState.Working ? "Working" : "Done",
            cwd,
            FormatElapsed(now - new DateTimeOffset(file.CreationTimeUtc, TimeSpan.Zero)),
            Kind: AgentKind.Codex,
            State: state,
            ToolKind: lastTool,
            CurrentAction: lastAction,
            DetailLine: detailLine,
            EditedCount: edits,
            ReadCount: reads,
            CommandCount: cmds,
            SearchCount: searches,
            WebCount: webs,
            SessionId: Path.GetFileNameWithoutExtension(file.Name),
            SourceTag: "Transcript");
    }

    private static void EnrichHookRecordFromClaudeJsonl(HookSessionRecord rec)
    {
        var fi = new FileInfo(rec.TranscriptPath);
        if (!fi.Exists) return;
        var parsed = ParseClaudeTranscriptTail(fi, DateTimeOffset.UtcNow);
        if (parsed is null) return;
        rec.EditedCount = Math.Max(rec.EditedCount, parsed.EditedCount);
        rec.ReadCount = Math.Max(rec.ReadCount, parsed.ReadCount);
        rec.CommandCount = Math.Max(rec.CommandCount, parsed.CommandCount);
        rec.SearchCount = Math.Max(rec.SearchCount, parsed.SearchCount);
        rec.WebCount = Math.Max(rec.WebCount, parsed.WebCount);
    }

    private static List<string> ReadTailLines(string path, int maxBytes)
    {
        var list = new List<string>();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > maxBytes)
            {
                fs.Seek(-maxBytes, SeekOrigin.End);
            }
            using var reader = new StreamReader(fs, Encoding.UTF8);
            if (fs.Position > 0) reader.ReadLine(); // Skip partial leading line
            while (!reader.EndOfStream)
            {
                var line = reader.ReadLine();
                if (!string.IsNullOrWhiteSpace(line)) list.Add(line);
            }
        }
        catch { }
        return list;
    }

    public static (AgentToolKind Kind, string ActionLabel) ClassifyToolAction(string toolName, string target)
    {
        string lower = (toolName ?? string.Empty).ToLowerInvariant();
        string shortTarget = Truncate(target, 42);

        if (lower.Contains("edit") || lower.Contains("write") || lower.Contains("patch") || lower.Contains("replace"))
        {
            return (AgentToolKind.Editing, string.IsNullOrEmpty(shortTarget) ? "Editing" : $"Editing {shortTarget}");
        }
        if (lower.Contains("read") || lower.Contains("view_file") || lower.Contains("read_file"))
        {
            return (AgentToolKind.Reading, string.IsNullOrEmpty(shortTarget) ? "Reading" : $"Reading {shortTarget}");
        }
        if (lower.Contains("bash") || lower.Contains("command") || lower.Contains("shell") || lower.Contains("exec"))
        {
            return (AgentToolKind.Command, string.IsNullOrEmpty(shortTarget) ? "Running a command" : $"Command: {shortTarget}");
        }
        if (lower.Contains("grep") || lower.Contains("glob") || lower.Contains("find") || lower.Contains("search_code") || lower == "search")
        {
            return (AgentToolKind.Searching, string.IsNullOrEmpty(shortTarget) ? "Searching the code" : $"Searching: {shortTarget}");
        }
        if (lower.Contains("web") || lower.Contains("url") || lower.Contains("fetch"))
        {
            return (AgentToolKind.Web, string.IsNullOrEmpty(shortTarget) ? "On the web" : $"Web: {shortTarget}");
        }
        if (lower.Contains("subagent") || lower == "task" || lower == "agent")
        {
            return (AgentToolKind.Subagent, string.IsNullOrEmpty(shortTarget) ? "A subagent" : $"Subagent: {shortTarget}");
        }
        if (lower.Contains("plan") || lower.Contains("todo") || lower.Contains("update_steps"))
        {
            return (AgentToolKind.Planning, "Planning");
        }
        if (lower.Contains("ask") || lower.Contains("question") || lower.Contains("permission"))
        {
            return (AgentToolKind.Asking, string.IsNullOrEmpty(shortTarget) ? "Needs you" : $"Needs you: {shortTarget}");
        }
        return (AgentToolKind.Other, string.IsNullOrWhiteSpace(toolName) ? "Thinking…" : $"{toolName}");
    }

    private static void IncrementToolCounter(HookSessionRecord rec, AgentToolKind kind)
    {
        switch (kind)
        {
            case AgentToolKind.Editing: rec.EditedCount++; break;
            case AgentToolKind.Reading: rec.ReadCount++; break;
            case AgentToolKind.Command: rec.CommandCount++; break;
            case AgentToolKind.Searching: rec.SearchCount++; break;
            case AgentToolKind.Web: rec.WebCount++; break;
        }
    }

    private static string ExtractToolTarget(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) return string.Empty;
        if (TryStr(obj, "file_path", out var fp) || TryStr(obj, "Path", out fp) || TryStr(obj, "path", out fp))
        {
            return Path.GetFileName(fp.TrimEnd('\\', '/'));
        }
        if (TryStr(obj, "toolSummary", out var sum) && !string.IsNullOrWhiteSpace(sum)) return sum;
        if (TryStr(obj, "CommandLine", out var cmd) || TryStr(obj, "command", out cmd))
        {
            return cmd.Trim();
        }
        if (TryStr(obj, "pattern", out var pat) || TryStr(obj, "query", out pat))
        {
            return pat.Trim();
        }
        if (TryStr(obj, "url", out var u) && Uri.TryCreate(u, UriKind.Absolute, out var uri))
        {
            return uri.Host;
        }
        if (TryStr(obj, "Role", out var r)) return r;
        return string.Empty;
    }

    private static AgentActivityItem ToActivityItem(HookSessionRecord rec, DateTimeOffset now, IntPtr hwnd, string sourceTag)
        => new(
            rec.DisplayName,
            rec.State switch
            {
                AgentState.Waiting => "Needs you",
                AgentState.Done => "Done",
                AgentState.Error => "Stopped with an error",
                AgentState.Listening => "Ready",
                _ => "Working"
            },
            string.IsNullOrWhiteSpace(rec.Workspace) ? rec.DisplayName : rec.Workspace,
            FormatElapsed(now - rec.StartedUtc),
            hwnd,
            rec.Kind,
            rec.State,
            rec.ToolKind,
            rec.CurrentAction,
            rec.DetailLine,
            rec.EditedCount,
            rec.ReadCount,
            rec.CommandCount,
            rec.SearchCount,
            rec.WebCount,
            rec.SessionId,
            sourceTag);

    private static bool TryStr(JsonElement el, string prop, out string value)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
        {
            value = v.GetString() ?? string.Empty;
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static string Truncate(string s, int max)
        => string.IsNullOrWhiteSpace(s) ? string.Empty : (s.Length <= max ? s.Trim() : s[..(max - 1)].TrimEnd() + "…");

    private static string? DetectTitleAgent(string title)
    {
        if (title.Contains("Antigravity", StringComparison.OrdinalIgnoreCase)) return "Antigravity";
        if (title.Contains("Claude Code", StringComparison.OrdinalIgnoreCase)) return "Claude Code";
        if (title.Contains("Codex", StringComparison.OrdinalIgnoreCase) && !title.Contains("Audio", StringComparison.OrdinalIgnoreCase)) return "Codex CLI";
        if (title.Contains("Cursor", StringComparison.OrdinalIgnoreCase) && !title.Contains("Mouse", StringComparison.OrdinalIgnoreCase)) return "Cursor";
        if (title.Contains("Copilot", StringComparison.OrdinalIgnoreCase)) return "Copilot Agent";
        return null;
    }

    private static string ExtractWorkspace(string? title, string fallback)
    {
        if (string.IsNullOrWhiteSpace(title)) return fallback;
        string part = title.Split(['-', '—', '–', '|'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? fallback;
        return string.IsNullOrWhiteSpace(part) ? fallback : part;
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1) return $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m";
        if (elapsed.TotalMinutes >= 1) return $"{(int)elapsed.TotalMinutes}m";
        return $"{Math.Max(1, (int)elapsed.TotalSeconds)}s";
    }

    private static Dictionary<uint, (IntPtr Hwnd, string Title)> CollectVisibleWindowsByPid()
    {
        var map = new Dictionary<uint, (IntPtr, string)>();
        try
        {
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                _ = GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();
                if (string.IsNullOrWhiteSpace(title)) return true;

                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid != 0 && !map.ContainsKey(pid))
                {
                    map[pid] = (hWnd, title);
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return map;
    }
}
