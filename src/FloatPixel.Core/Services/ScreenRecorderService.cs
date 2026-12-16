using System.Diagnostics;
using System.Drawing;

namespace FloatPixel.Core.Services;

/// <summary>
/// Built-in FFmpeg gdigrab screen recorder for standalone MP4 recording when OBS is not active.
/// </summary>
public sealed class ScreenRecorderService : IDisposable
{
    private Process? _process;
    private DateTimeOffset _startedUtc;
    private readonly StringBuilderErrorTail _stderrTail = new();

    public bool IsRecording => _process is { HasExited: false };
    public string? CurrentOutputPath { get; private set; }
    public string? LastError { get; private set; }
    public TimeSpan Elapsed => IsRecording ? DateTimeOffset.UtcNow - _startedUtc : TimeSpan.Zero;

    public static string? ResolveFfmpegPath()
    {
        string?[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
            @"C:\ffmpeg\bin\ffmpeg.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "ffmpeg.exe")
        ];

        foreach (var path in candidates)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                return path;
            }
        }

        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var full = Path.Combine(dir, "ffmpeg.exe");
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    public static string BuildFfmpegArguments(int x, int y, int width, int height, int fps, string outputPath)
    {
        int evenW = Math.Max(2, width & ~1);
        int evenH = Math.Max(2, height & ~1);
        int safeFps = Math.Clamp(fps, 15, 60);
        return $"-y -f gdigrab -framerate {safeFps} -offset_x {x} -offset_y {y} -video_size {evenW}x{evenH} -i desktop " +
               $"-c:v libx264 -preset ultrafast -tune zerolatency -pix_fmt yuv420p -movflags +faststart \"{outputPath}\"";
    }

    public bool StartRecording(Rectangle captureBounds, int fps = 30)
    {
        if (IsRecording) return true;
        LastError = null;
        _stderrTail.Clear();

        string? ffmpeg = ResolveFfmpegPath();
        if (string.IsNullOrWhiteSpace(ffmpeg))
        {
            LastError = "ffmpeg.exe was not found on this PC.";
            return false;
        }

        try
        {
            string videosDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "FloatPixel");
            Directory.CreateDirectory(videosDir);
            string outputPath = Path.Combine(videosDir, $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            string args = BuildFfmpegArguments(captureBounds.Left, captureBounds.Top, captureBounds.Width, captureBounds.Height, fps, outputPath);

            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data)) _stderrTail.Append(e.Data);
            };
            proc.OutputDataReceived += (_, _) => { };

            if (!proc.Start())
            {
                LastError = "Failed to start ffmpeg process.";
                proc.Dispose();
                return false;
            }

            proc.BeginErrorReadLine();
            proc.BeginOutputReadLine();

            Thread.Sleep(180);
            if (proc.HasExited && proc.ExitCode != 0)
            {
                LastError = _stderrTail.ReadLastLine() ?? $"ffmpeg exited ({proc.ExitCode}).";
                proc.Dispose();
                return false;
            }

            _process = proc;
            _startedUtc = DateTimeOffset.UtcNow;
            CurrentOutputPath = outputPath;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public async Task<(bool Ok, string? FilePath, TimeSpan Duration)> StopRecordingAsync()
    {
        var proc = _process;
        string? output = CurrentOutputPath;
        TimeSpan duration = Elapsed;

        _process = null;
        CurrentOutputPath = null;

        if (proc is null)
        {
            return (false, null, TimeSpan.Zero);
        }

        try
        {
            if (!proc.HasExited)
            {
                try
                {
                    await proc.StandardInput.WriteAsync("q\r\n");
                    await proc.StandardInput.FlushAsync();
                }
                catch { }

                bool exited = await Task.Run(() => proc.WaitForExit(5000));
                if (!exited && !proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1500);
                }
            }

            bool exists = !string.IsNullOrWhiteSpace(output) && File.Exists(output) && new FileInfo(output).Length > 0;
            if (!exists)
            {
                LastError ??= _stderrTail.ReadLastLine() ?? "No video output was written.";
            }
            return (exists, exists ? output : null, duration);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return (false, null, duration);
        }
        finally
        {
            proc.Dispose();
        }
    }

    public void Dispose()
    {
        if (_process is { HasExited: false } proc)
        {
            try
            {
                proc.StandardInput.Write("q\r\n");
                proc.StandardInput.Flush();
                if (!proc.WaitForExit(1500)) proc.Kill(entireProcessTree: true);
            }
            catch { }
        }
        _process?.Dispose();
        _process = null;
    }

    private sealed class StringBuilderErrorTail
    {
        private string? _lastLine;
        public void Clear() => Volatile.Write(ref _lastLine, null);
        public void Append(string line) => Volatile.Write(ref _lastLine, line);
        public string? ReadLastLine() => Volatile.Read(ref _lastLine);
    }
}
