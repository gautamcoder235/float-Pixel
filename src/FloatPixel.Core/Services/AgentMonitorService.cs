using System.Diagnostics;

namespace FloatPixel.Core.Services;

public sealed record AgentActivityItem(
    string Name,
    string Status,
    string Workspace,
    string ElapsedLabel);

public sealed class AgentMonitorService
{
    private readonly Dictionary<int, DateTimeOffset> _firstSeen = new();

    private static readonly (string ProcessPattern, string DisplayName)[] KnownAgents =
    [
        ("antigravity", "Antigravity"),
        ("claude", "Claude Code"),
        ("codex", "Codex CLI"),
        ("cursor", "Cursor"),
        ("copilot", "Copilot Agent")
    ];

    public IReadOnlyList<AgentActivityItem> PollActiveAgents()
    {
        var results = new List<AgentActivityItem>();
        var alivePids = new HashSet<int>();
        var now = DateTimeOffset.UtcNow;

        try
        {
            foreach (var proc in Process.GetProcesses())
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
                            if (!_firstSeen.ContainsKey(proc.Id))
                            {
                                _firstSeen[proc.Id] = proc.StartTime.ToUniversalTime();
                            }
                            var elapsed = now - _firstSeen[proc.Id];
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
        catch { }

        foreach (var stale in _firstSeen.Keys.Where(k => !alivePids.Contains(k)).ToList())
        {
            _firstSeen.Remove(stale);
        }

        return results;
    }
}
