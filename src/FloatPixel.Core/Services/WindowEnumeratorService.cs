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

public readonly record struct WindowIconHandle(IntPtr Handle, bool OwnsHandle);

/// <summary>
/// Win32 window enumeration, window control, and fullscreen detection service.
/// </summary>
public sealed class WindowEnumeratorService
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int GCLP_HICON = -14;
    private const int GCLP_HICONSM = -34;
    private const uint GW_OWNER = 4;

    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;

    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_GETICON = 0x007F;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const int ICON_SMALL2 = 2;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const int DWMWA_CLOAKED = 14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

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

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static extern nint GetClassLongPtr(IntPtr hWnd, int nIndex);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd,
        uint Msg,
        IntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(
        string lpszFile,
        int nIconIndex,
        int cxIcon,
        int cyIcon,
        [Out] IntPtr[] phicon,
        [Out] uint[] piconid,
        uint nIcons,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        StringBuilder lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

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

    public bool IsWindowMinimized(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && IsWindow(hwnd) && IsIconic(hwnd);

    public IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

    /// <summary>
    /// Resolves the backing executable path for <paramref name="hwnd"/>, unwrapping UWP
    /// <c>ApplicationFrameWindow</c> hosts to their inner <c>CoreWindow</c> process when present.
    /// </summary>
    public string GetWindowExecutablePath(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return string.Empty;

        GetWindowThreadProcessId(hwnd, out uint hostPid);
        uint targetPid = hostPid;

        if (string.Equals(ReadClassName(hwnd), "ApplicationFrameWindow", StringComparison.Ordinal))
        {
            IntPtr childHwnd = FindCoreWindowChild(hwnd, hostPid);
            if (childHwnd != IntPtr.Zero)
            {
                GetWindowThreadProcessId(childHwnd, out uint childPid);
                if (childPid != 0)
                {
                    targetPid = childPid;
                }
            }
        }

        return QueryExecutablePathByPid(targetPid);
    }

    /// <summary>
    /// Extracts a native <c>HICON</c> for <paramref name="hwnd"/> via <c>WM_GETICON</c>,
    /// class icon, or process executable fallback. When <see cref="WindowIconHandle.OwnsHandle"/>
    /// is <see langword="true"/>, the caller must release the handle with <see cref="DestroyIconHandle"/>.
    /// </summary>
    public WindowIconHandle ExtractWindowIconHandle(IntPtr hwnd, int desiredSize = 48)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return default;

        IntPtr hIcon = TrySendGetIcon(hwnd, ICON_BIG);
        if (hIcon != IntPtr.Zero) return new WindowIconHandle(hIcon, OwnsHandle: false);

        IntPtr coreChild = IntPtr.Zero;
        if (string.Equals(ReadClassName(hwnd), "ApplicationFrameWindow", StringComparison.Ordinal))
        {
            GetWindowThreadProcessId(hwnd, out uint hostPid);
            coreChild = FindCoreWindowChild(hwnd, hostPid);
            if (coreChild != IntPtr.Zero)
            {
                hIcon = TrySendGetIcon(coreChild, ICON_BIG);
                if (hIcon != IntPtr.Zero) return new WindowIconHandle(hIcon, OwnsHandle: false);
            }
        }

        hIcon = TryGetClassIcon(hwnd, GCLP_HICON);
        if (hIcon != IntPtr.Zero) return new WindowIconHandle(hIcon, OwnsHandle: false);

        string exePath = GetWindowExecutablePath(hwnd);
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var exeHandle = ExtractExecutableIconHandle(exePath, desiredSize);
            if (exeHandle.Handle != IntPtr.Zero) return exeHandle;
        }

        hIcon = TrySendGetIcon(hwnd, ICON_SMALL2);
        if (hIcon != IntPtr.Zero) return new WindowIconHandle(hIcon, OwnsHandle: false);

        hIcon = TrySendGetIcon(hwnd, ICON_SMALL);
        if (hIcon != IntPtr.Zero) return new WindowIconHandle(hIcon, OwnsHandle: false);

        if (coreChild != IntPtr.Zero)
        {
            hIcon = TrySendGetIcon(coreChild, ICON_SMALL2);
            if (hIcon != IntPtr.Zero) return new WindowIconHandle(hIcon, OwnsHandle: false);
        }

        hIcon = TryGetClassIcon(hwnd, GCLP_HICONSM);
        return hIcon != IntPtr.Zero ? new WindowIconHandle(hIcon, OwnsHandle: false) : default;
    }

    /// <summary>
    /// Extracts a high-resolution icon directly from <paramref name="exePath"/>. Caller owns the returned handle.
    /// </summary>
    public WindowIconHandle ExtractExecutableIconHandle(string exePath, int desiredSize = 48)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return default;

        try
        {
            var icons = new IntPtr[1];
            var ids = new uint[1];
            uint count = PrivateExtractIconsW(exePath, 0, desiredSize, desiredSize, icons, ids, 1, 0);
            if (count > 0 && count != uint.MaxValue && icons[0] != IntPtr.Zero)
            {
                return new WindowIconHandle(icons[0], OwnsHandle: true);
            }
        }
        catch
        {
            // Fall through to SHGetFileInfoW.
        }

        try
        {
            var shfi = new SHFILEINFO();
            IntPtr res = SHGetFileInfoW(exePath, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
            if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                return new WindowIconHandle(shfi.hIcon, OwnsHandle: true);
            }
        }
        catch
        {
            // Ignore shell extraction failures.
        }

        return default;
    }

    /// <summary>Destroys an owned native <c>HICON</c> handle.</summary>
    public static void DestroyIconHandle(IntPtr hIcon)
    {
        if (hIcon != IntPtr.Zero)
        {
            DestroyIcon(hIcon);
        }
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

    private static IntPtr TrySendGetIcon(IntPtr hwnd, int iconType)
    {
        try
        {
            IntPtr ok = SendMessageTimeoutW(
                hwnd,
                WM_GETICON,
                (IntPtr)iconType,
                IntPtr.Zero,
                SMTO_ABORTIFHUNG,
                60,
                out IntPtr result);
            return ok != IntPtr.Zero ? result : IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static IntPtr TryGetClassIcon(IntPtr hwnd, int index)
    {
        try
        {
            return (IntPtr)GetClassLongPtr(hwnd, index);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static IntPtr FindCoreWindowChild(IntPtr parentHwnd, uint hostPid)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parentHwnd, (child, _) =>
        {
            GetWindowThreadProcessId(child, out uint childPid);
            if (childPid != 0 && childPid != hostPid)
            {
                found = child;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string QueryExecutablePathByPid(uint pid)
    {
        if (pid == 0) return string.Empty;

        IntPtr hProc = IntPtr.Zero;
        try
        {
            hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return string.Empty;

            var sb = new StringBuilder(512);
            uint len = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(hProc, 0, sb, ref len) && len > 0
                ? sb.ToString()
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (hProc != IntPtr.Zero)
            {
                CloseHandle(hProc);
            }
        }
    }
}
