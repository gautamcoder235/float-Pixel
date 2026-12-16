using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FloatPixel.Core.Services;

public sealed record AgentActivityItem(
    string Name,
    string Status,
    string Workspace,
    string ElapsedLabel,
    IntPtr WindowHwnd = default);

public sealed class AgentMonitorService
{
    private readonly Dictionary<string, (string DisplayName, DateTimeOffset FirstSeen)> _tracked = new(StringComparer.OrdinalIgnoreCase);

    private static readonly (string Pattern, string DisplayName, bool RequireWindowTitle)[] ProcessAgents =
    [
        ("antigravity", "Antigravity", true),
        ("cursor", "Cursor", true),
        ("windsurf", "Windsurf", true),
        ("claude", "Claude Code", false),
        ("codex", "Codex CLI", false),
        ("gemini", "Gemini CLI", false),
        ("aider", "Aider", false),
        ("opencode", "OpenCode", false),
        ("goose", "Goose Agent", false),
        ("copilot", "Copilot Agent", false)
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

    public IReadOnlyList<AgentActivityItem> PollActiveAgents()
        => PollAgents(out _);

    public IReadOnlyList<AgentActivityItem> PollAgents(out IReadOnlyList<string> completedNames)
    {
        var results = new List<AgentActivityItem>();
        var finished = new List<string>();
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;

        var visibleWindowsByPid = CollectVisibleWindowsByPid();
        var seenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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

                        foreach (var (pattern, display, requireTitle) in ProcessAgents)
                        {
                            if (!pname.Contains(pattern, StringComparison.OrdinalIgnoreCase)) continue;
                            if (requireTitle && string.IsNullOrWhiteSpace(winInfo.Title)) continue;

                            string workspace = ExtractWorkspace(winInfo.Title, display);
                            string dedupKey = $"{display}|{workspace}";
                            if (!seenEntries.Add(dedupKey)) break;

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

                            var elapsed = now - entry.FirstSeen;
                            results.Add(new AgentActivityItem(
                                display,
                                string.IsNullOrWhiteSpace(winInfo.Title) ? "CLI session" : "Active session",
                                workspace,
                                FormatElapsed(elapsed),
                                winInfo.Hwnd));
                            break;
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        // Detect active agent IDE/terminal sessions by top-level window title keywords
        foreach (var kvp in visibleWindowsByPid)
        {
            string title = kvp.Value.Title;
            string? detected = DetectTitleAgent(title);
            if (detected is null) continue;

            string workspace = ExtractWorkspace(title, detected);
            string dedupKey = $"{detected}|{workspace}";
            if (!seenEntries.Add(dedupKey)) continue;

            string trackKey = $"hwnd:{kvp.Value.Hwnd.ToInt64()}";
            activeKeys.Add(trackKey);
            if (!_tracked.TryGetValue(trackKey, out var entry))
            {
                entry = (detected, now);
                _tracked[trackKey] = entry;
            }

            results.Add(new AgentActivityItem(
                detected,
                "Active session",
                workspace,
                FormatElapsed(now - entry.FirstSeen),
                kvp.Value.Hwnd));
        }

        // Detect active local agent session logs modified in the last 3 minutes (Antigravity / Claude / Codex)
        DetectRecentSessionArtifacts(results, seenEntries, activeKeys, now);

        foreach (var kvp in _tracked.Where(k => !activeKeys.Contains(k.Key)).ToList())
        {
            finished.Add(kvp.Value.DisplayName);
            _tracked.Remove(kvp.Key);
        }

        completedNames = finished;
        return results;
    }

    private void DetectRecentSessionArtifacts(
        List<AgentActivityItem> results,
        HashSet<string> seenEntries,
        HashSet<string> activeKeys,
        DateTimeOffset now)
    {
        try
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            CheckRecentSessionDir(
                Path.Combine(userProfile, ".gemini", "antigravity", "brain"),
                "Antigravity",
                "Thinking / Active",
                results, seenEntries, activeKeys, now);
            CheckRecentSessionDir(
                Path.Combine(userProfile, ".claude", "projects"),
                "Claude Code",
                "Active session",
                results, seenEntries, activeKeys, now);
            CheckRecentSessionDir(
                Path.Combine(userProfile, ".codex", "sessions"),
                "Codex CLI",
                "Active session",
                results, seenEntries, activeKeys, now);
        }
        catch { }
    }

    private void CheckRecentSessionDir(
        string rootDir,
        string displayName,
        string statusLabel,
        List<AgentActivityItem> results,
        HashSet<string> seenEntries,
        HashSet<string> activeKeys,
        DateTimeOffset now)
    {
        if (!Directory.Exists(rootDir)) return;
        try
        {
            var latest = new DirectoryInfo(rootDir)
                .EnumerateDirectories()
                .OrderByDescending(d => d.LastWriteTimeUtc)
                .FirstOrDefault();

            if (latest is null) return;
            var age = DateTime.UtcNow - latest.LastWriteTimeUtc;
            if (age > TimeSpan.FromMinutes(3)) return;

            string label = latest.Name.Length > 14 ? $"{displayName} session" : latest.Name;
            string dedupKey = $"{displayName}|artifact";
            if (seenEntries.Any(s => s.StartsWith($"{displayName}|", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            if (!seenEntries.Add(dedupKey)) return;

            string trackKey = $"dir:{displayName}";
            activeKeys.Add(trackKey);
            if (!_tracked.TryGetValue(trackKey, out var entry))
            {
                entry = (displayName, new DateTimeOffset(latest.CreationTimeUtc, TimeSpan.Zero));
                _tracked[trackKey] = entry;
            }

            results.Add(new AgentActivityItem(
                displayName,
                statusLabel,
                label,
                FormatElapsed(now - entry.FirstSeen)));
        }
        catch { }
    }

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
