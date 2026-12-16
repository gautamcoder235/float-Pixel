using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FloatPixel.Core.Services;

public sealed record OpenWindowInfo(
    IntPtr Hwnd,
    string Title,
    string ProcessName,
    int ProcessId,
    bool IsMinimized,
    bool IsForeground);

public readonly record struct ScreenBounds(int Left, int Top, int Width, int Height);

/// <summary>
/// Win32 window enumeration, window control, and fullscreen detection service.
/// </summary>
public sealed class WindowEnumeratorService
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const uint GW_OWNER = 4;

    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;

    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x0010;
    private const int DWMWA_CLOAKED = 14;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    public IReadOnlyList<OpenWindowInfo> EnumerateWindows(bool excludeCurrentProcess = true)
    {
        var results = new List<OpenWindowInfo>();
        var shellHwnd = GetShellWindow();
        var desktopHwnd = GetDesktopWindow();
        var foregroundHwnd = GetForegroundWindow();
        int selfPid = Environment.ProcessId;
        var processNames = new Dictionary<int, string>();

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == IntPtr.Zero || hwnd == shellHwnd || hwnd == desktopHwnd)
                return true;

            if (!IsWindowVisible(hwnd))
                return true;

            int length = GetWindowTextLengthW(hwnd);
            if (length <= 0)
                return true;

            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            bool isAppWindow = (exStyle & WS_EX_APPWINDOW) != 0;

            if (!isAppWindow)
            {
                if ((exStyle & WS_EX_TOOLWINDOW) != 0 || (exStyle & WS_EX_NOACTIVATE) != 0)
                    return true;

                if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)
                    return true;
            }

            if (IsCloaked(hwnd))
                return true;

            var titleSb = new StringBuilder(length + 1);
            GetWindowTextW(hwnd, titleSb, titleSb.Capacity);
            var title = titleSb.ToString().Trim();
            if (string.IsNullOrWhiteSpace(title))
                return true;

            var className = ReadClassName(hwnd);
            if (IsIgnoredShellClass(className))
                return true;

            GetWindowThreadProcessId(hwnd, out uint pidRaw);
            int pid = (int)pidRaw;
            if (excludeCurrentProcess && pid == selfPid)
                return true;

            if (!processNames.TryGetValue(pid, out var processName))
            {
                processName = ResolveProcessName(pid);
                processNames[pid] = processName;
            }

            results.Add(new OpenWindowInfo(
                hwnd,
                title,
                processName,
                pid,
                IsIconic(hwnd),
                hwnd == foregroundHwnd));

            return true;
        }, IntPtr.Zero);

        return results;
    }

    public bool ActivateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;

        if (IsIconic(hwnd))
        {
            ShowWindowAsync(hwnd, SW_RESTORE);
        }
        else
        {
            ShowWindowAsync(hwnd, SW_SHOW);
        }

        if (SetForegroundWindow(hwnd))
        {
            BringWindowToTop(hwnd);
            return true;
        }

        var fg = GetForegroundWindow();
        uint currentThread = GetCurrentThreadId();
        uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        bool attached = false;

        try
        {
            if (fgThread != 0 && fgThread != currentThread)
            {
                attached = AttachThreadInput(currentThread, fgThread, true);
            }
            BringWindowToTop(hwnd);
            return SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, fgThread, false);
            }
        }
    }

    public bool MinimizeWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        return ShowWindowAsync(hwnd, SW_MINIMIZE);
    }

    public bool CloseWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        return PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public bool IsForegroundFullscreen(ScreenBounds targetScreenBounds) =>
        IsForegroundFullscreen(
            targetScreenBounds.Left,
            targetScreenBounds.Top,
            targetScreenBounds.Width,
            targetScreenBounds.Height);

    public bool IsForegroundFullscreen(int left, int top, int width, int height)
    {
        if (width <= 0 || height <= 0) return false;

        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == GetShellWindow() || fg == GetDesktopWindow())
            return false;

        if (!IsWindowVisible(fg) || IsIconic(fg))
            return false;

        GetWindowThreadProcessId(fg, out uint pid);
        if ((int)pid == Environment.ProcessId)
            return false;

        var className = ReadClassName(fg);
        if (IsIgnoredShellClass(className))
            return false;

        if (!GetWindowRect(fg, out RECT rect))
            return false;

        const int tolerance = 2;
        int right = left + width;
        int bottom = top + height;

        return rect.Left <= left + tolerance &&
               rect.Top <= top + tolerance &&
               rect.Right >= right - tolerance &&
               rect.Bottom >= bottom - tolerance;
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        try
        {
            return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetClassNameW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static bool IsIgnoredShellClass(string className) =>
        className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    private static string ResolveProcessName(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }
}
