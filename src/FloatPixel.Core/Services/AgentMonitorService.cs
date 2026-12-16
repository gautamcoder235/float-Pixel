using System.Diagnostics;

namespace FloatPixel.Core.Services;

public sealed record AgentActivityItem(
    string Name,
    string Status,
    string Workspace,
    string ElapsedLabel);

public sealed class AgentMonitorService
{
    private readonly Dictionary<int, (string DisplayName, DateTimeOffset FirstSeen)> _tracked = new();

    private static readonly (string ProcessPattern, string DisplayName)[] KnownAgents =
    [
        ("antigravity", "Antigravity"),
        ("claude", "Claude Code"),
        ("codex", "Codex CLI"),
        ("cursor", "Cursor"),
        ("copilot", "Copilot Agent")
    ];

    public IReadOnlyList<AgentActivityItem> PollActiveAgents()
        => PollAgents(out _);

    public IReadOnlyList<AgentActivityItem> PollAgents(out IReadOnlyList<string> completedNames)
    {
        var results = new List<AgentActivityItem>();
        var finished = new List<string>();
        var alivePids = new HashSet<int>();
        var now = DateTimeOffset.UtcNow;

        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        var pname = proc.ProcessName;
                        foreach (var (pattern, display) in KnownAgents)
                        {
                            if (pname.Contains(pattern, StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                            {
                                alivePids.Add(proc.Id);
                                if (!_tracked.TryGetValue(proc.Id, out var entry))
                                {
                                    DateTimeOffset startUtc;
                                    try { startUtc = proc.StartTime.ToUniversalTime(); }
                                    catch { startUtc = now; }
                                    entry = (display, startUtc);
                                    _tracked[proc.Id] = entry;
                                }
                                var elapsed = now - entry.FirstSeen;
                                string title = proc.MainWindowTitle;
                                string workspace = title.Split(['-', '—', '/'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? display;

                                results.Add(new AgentActivityItem(
                                    display,
                                    "Active session",
                                    workspace,
                                    elapsed.TotalMinutes >= 1 ? $"{(int)elapsed.TotalMinutes}m" : $"{Math.Max(1, (int)elapsed.TotalSeconds)}s"));
                                break;
                            }
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        foreach (var kvp in _tracked.Where(k => !alivePids.Contains(k.Key)).ToList())
        {
            finished.Add(kvp.Value.DisplayName);
            _tracked.Remove(kvp.Key);
        }

        completedNames = finished;
        return results;
    }
}
