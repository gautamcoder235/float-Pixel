using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FloatPixel.Core.Services;

public readonly record struct MemoryTrimResult(double BeforeMb, double AfterMb, double FreedMb);

/// <summary>
/// Manages working-set memory trimming (passive background trim and user-triggered
/// deep GC + working-set compaction) adapted from OpenPixel patterns.
/// </summary>
public static class MemoryTrimmer
{
    private static readonly object Gate = new();
    private static DateTimeOffset _lastTrimUtc = DateTimeOffset.MinValue;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    public static void TrimIfDue(int minIntervalSeconds = 120)
    {
        lock (Gate)
        {
            if ((DateTimeOffset.UtcNow - _lastTrimUtc).TotalSeconds < minIntervalSeconds)
            {
                return;
            }
            _lastTrimUtc = DateTimeOffset.UtcNow;
        }

        try
        {
            GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Ignore working-set trim errors under restricted tokens
        }
    }

    public static MemoryTrimResult TrimNow()
    {
        double beforeMb = 0;
        double afterMb = 0;

        try
        {
            using var procBefore = Process.GetCurrentProcess();
            beforeMb = procBefore.WorkingSet64 / (1024.0 * 1024.0);

            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);

            using var procAfter = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(procAfter.Handle, new IntPtr(-1), new IntPtr(-1));
            procAfter.Refresh();
            afterMb = procAfter.WorkingSet64 / (1024.0 * 1024.0);

            lock (Gate)
            {
                _lastTrimUtc = DateTimeOffset.UtcNow;
            }
        }
        catch
        {
            // Return best-effort measurement
        }

        double freed = Math.Max(0, beforeMb - afterMb);
        return new MemoryTrimResult(beforeMb, afterMb, freed);
    }
}
