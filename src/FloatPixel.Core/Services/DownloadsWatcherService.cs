namespace FloatPixel.Core.Services;

public sealed record ActiveDownloadInfo(
    string FileName,
    string FullPath,
    long BytesReceived,
    double BytesPerSecond,
    bool IsActive);

/// <summary>
/// Watches the user's Downloads folder for active browser/app partial downloads
/// and signals completion so Float Pixel can show live download pills and optionally
/// route finished files to the File Shelf.
/// </summary>
public sealed class DownloadsWatcherService : IDisposable
{
    private static readonly string[] TempExtensions =
    [
        ".crdownload",
        ".part",
        ".download",
        ".partial",
        ".opdownload",
        ".tmp",
        ".!ut",
        ".aria2"
    ];

    private readonly string _downloadsPath;
    private readonly FileSystemWatcher? _watcher;
    private readonly HashSet<string> _seenTempPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    private string? _lastTrackedPath;
    private long _lastBytes;
    private DateTimeOffset _lastSampleTime = DateTimeOffset.UtcNow;

    public event Action<string, string>? DownloadCompleted;

    public ActiveDownloadInfo? CurrentDownload { get; private set; }

    public bool IsEnabled { get; set; } = true;

    public DownloadsWatcherService()
    {
        _downloadsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

        if (!Directory.Exists(_downloadsPath))
        {
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(_downloadsPath)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };
            _watcher.Created += OnFileChanged;
            _watcher.Changed += OnFileChanged;
            _watcher.Renamed += OnFileRenamed;
        }
        catch
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    public ActiveDownloadInfo? Poll()
    {
        if (!IsEnabled || !Directory.Exists(_downloadsPath))
        {
            CurrentDownload = null;
            return null;
        }

        try
        {
            string? activePath = null;
            long activeSize = 0;
            DateTime latestWrite = DateTime.MinValue;

            foreach (var file in Directory.EnumerateFiles(_downloadsPath))
            {
                if (!IsTempDownloadFile(file)) continue;

                var info = new FileInfo(file);
                if (info.LastWriteTimeUtc > latestWrite)
                {
                    latestWrite = info.LastWriteTimeUtc;
                    activePath = file;
                    activeSize = info.Exists ? info.Length : 0;
                }

                lock (_gate)
                {
                    _seenTempPaths.Add(file);
                }
            }

            if (activePath is null)
            {
                _lastTrackedPath = null;
                _lastBytes = 0;
                CurrentDownload = null;
                return null;
            }

            var now = DateTimeOffset.UtcNow;
            double bps = 0;
            if (string.Equals(_lastTrackedPath, activePath, StringComparison.OrdinalIgnoreCase))
            {
                double dt = (now - _lastSampleTime).TotalSeconds;
                if (dt > 0.2 && activeSize >= _lastBytes)
                {
                    bps = (activeSize - _lastBytes) / dt;
                }
            }

            _lastTrackedPath = activePath;
            _lastBytes = activeSize;
            _lastSampleTime = now;

            var displayName = StripTempExtension(Path.GetFileName(activePath));
            CurrentDownload = new ActiveDownloadInfo(displayName, activePath, activeSize, bps, true);
            return CurrentDownload;
        }
        catch
        {
            CurrentDownload = null;
            return null;
        }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsEnabled) return;
        if (IsTempDownloadFile(e.FullPath))
        {
            lock (_gate)
            {
                _seenTempPaths.Add(e.FullPath);
            }
        }
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        if (!IsEnabled) return;

        bool wasTracked;
        lock (_gate)
        {
            wasTracked = _seenTempPaths.Remove(e.OldFullPath);
        }

        if (wasTracked && !IsTempDownloadFile(e.FullPath) && File.Exists(e.FullPath))
        {
            CurrentDownload = null;
            DownloadCompleted?.Invoke(e.FullPath, Path.GetFileName(e.FullPath));
        }
    }

    public static bool IsTempDownloadFile(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return false;

        foreach (var tempExt in TempExtensions)
        {
            if (string.Equals(ext, tempExt, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string StripTempExtension(string fileName)
    {
        foreach (var tempExt in TempExtensions)
        {
            if (fileName.EndsWith(tempExt, StringComparison.OrdinalIgnoreCase))
            {
                return fileName[..^tempExt.Length];
            }
        }

        return fileName;
    }

    public static string FormatRate(double bytesPerSecond)
    {
        if (bytesPerSecond < 1024) return "Downloading";
        double kb = bytesPerSecond / 1024.0;
        if (kb < 1024) return $"{kb:0} KB/s";
        return $"{kb / 1024.0:0.0} MB/s";
    }

    public void Dispose()
    {
        _watcher?.Dispose();
    }
}
