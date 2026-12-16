using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FloatPixel.Views;

/// <summary>
/// Borderless desktop background window hosting looping local video (<c>.mp4/.mov/.wmv/.webm</c>)
/// or stretched image (<c>.png/.jpg</c>) wallpapers behind desktop icons via <c>Progman 0x052C WorkerW</c>,
/// with graceful fallback to <c>HWND_BOTTOM</c> + <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE</c>.
/// </summary>
public partial class LiveWallpaperWindow : Window, IDisposable
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const uint WM_SPAWN_WORKER = 0x052C;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const uint SMTO_NORMAL = 0x0000;

    private static readonly IntPtr HWND_BOTTOM = new(1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".wmv", ".webm", ".mkv", ".avi", ".m4v"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif"
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    private IntPtr _hwnd;
    private IntPtr _workerWHwnd;
    private bool _isWorkerWAttached;
    private bool _isDisposed;
    private bool _isVideoActive;
    private string? _pendingPath;
    private Stretch _stretch = Stretch.UniformToFill;
    private System.Drawing.Rectangle? _targetPhysicalBounds;

    /// <summary>Raised when media playback fails for the configured file.</summary>
    public event EventHandler<string>? MediaFailed;

    /// <summary>Gets whether the window is parented to the desktop <c>WorkerW</c> host.</summary>
    public bool IsWorkerWAttached => _isWorkerWAttached;

    /// <summary>Gets whether a video or image wallpaper is currently active.</summary>
    public bool IsPlaying { get; private set; }

    /// <summary>Gets the file path currently loaded in the wallpaper window.</summary>
    public string? CurrentSourcePath { get; private set; }

    /// <summary>Gets the current video volume percentage (0–100).</summary>
    public int VolumePercent { get; private set; }

    /// <summary>Gets the current dim overlay percentage (0–95).</summary>
    public int DimPercent { get; private set; } = 20;

    public LiveWallpaperWindow()
    {
        InitializeComponent();
        SetDim(DimPercent);
        SetVolume(0);

        Loaded += (_, _) =>
        {
            ApplyDesktopBounds();
            if (!string.IsNullOrWhiteSpace(_pendingPath))
            {
                var pending = _pendingPath;
                _pendingPath = null;
                LoadWallpaper(pending);
            }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        AttachToDesktop(_targetPhysicalBounds);
    }

    protected override void OnClosed(EventArgs e)
    {
        Stop();
        DetachFromWorkerW();
        base.OnClosed(e);
    }

    /// <summary>
    /// Configures wallpaper source path, volume (0–100), dim overlay (0–95), and stretch mode.
    /// </summary>
    public void Configure(
        string? filePath,
        int volumePercent = 0,
        int dimPercent = 20,
        Stretch stretch = Stretch.UniformToFill)
    {
        SetVolume(volumePercent);
        SetDim(dimPercent);
        SetStretch(stretch);
        LoadWallpaper(filePath);
    }

    /// <summary>
    /// Attaches the window behind desktop icons via <c>Progman 0x052C WorkerW</c>,
    /// falling back gracefully to <c>HWND_BOTTOM</c> if <c>WorkerW</c> is unavailable.
    /// </summary>
    public void AttachToDesktop(System.Drawing.Rectangle? targetPhysicalBounds = null)
    {
        _targetPhysicalBounds = targetPhysicalBounds;
        if (_hwnd == IntPtr.Zero || _isDisposed) return;

        IntPtr workerW = FindOrSpawnWorkerW();
        if (workerW != IntPtr.Zero)
        {
            IntPtr prevParent = SetParent(_hwnd, workerW);
            if (prevParent != IntPtr.Zero || Marshal.GetLastWin32Error() == 0)
            {
                _workerWHwnd = workerW;
                _isWorkerWAttached = true;
                ApplyDesktopBounds();
                return;
            }
        }

        // Graceful fallback: keep top-level behind all normal windows without stealing focus or clicks
        _isWorkerWAttached = false;
        _workerWHwnd = IntPtr.Zero;
        ApplyDesktopBounds();
    }

    private void ApplyDesktopBounds()
    {
        if (_hwnd == IntPtr.Zero || _isDisposed) return;

        var bounds = _targetPhysicalBounds
            ?? System.Windows.Forms.Screen.PrimaryScreen?.Bounds
            ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);

        if (_isWorkerWAttached && _workerWHwnd != IntPtr.Zero)
        {
            int x = bounds.Left;
            int y = bounds.Top;
            if (GetWindowRect(_workerWHwnd, out var workerRect))
            {
                x = bounds.Left - workerRect.Left;
                y = bounds.Top - workerRect.Top;
            }

            SetWindowPos(_hwnd, IntPtr.Zero, x, y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        else
        {
            SetWindowPos(_hwnd, HWND_BOTTOM, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    /// <summary>
    /// Loads and loops a local video (<c>.mp4/.mov/.wmv/.webm</c>) or displays a static image (<c>.png/.jpg</c>).
    /// </summary>
    public bool LoadWallpaper(string? filePath)
    {
        if (_isDisposed) return false;

        if (!IsLoaded)
        {
            _pendingPath = filePath;
            return true;
        }

        Stop();

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            CurrentSourcePath = null;
            return false;
        }

        string ext = Path.GetExtension(filePath);
        CurrentSourcePath = filePath;

        if (ImageExtensions.Contains(ext))
        {
            return LoadImageInternal(filePath);
        }

        if (VideoExtensions.Contains(ext))
        {
            return LoadVideoInternal(filePath);
        }

        // Unknown extension: try image first, then video
        return LoadImageInternal(filePath) || LoadVideoInternal(filePath);
    }

    /// <summary>Sets the video wallpaper audio volume (0–100).</summary>
    public void SetVolume(int volumePercent)
    {
        VolumePercent = Math.Clamp(volumePercent, 0, 100);
        WallpaperMedia.IsMuted = VolumePercent <= 0;
        WallpaperMedia.Volume = VolumePercent / 100.0;
    }

    /// <summary>Sets the dark dim overlay intensity percentage (0–95).</summary>
    public void SetDim(int dimPercent)
    {
        DimPercent = Math.Clamp(dimPercent, 0, 95);
        DimOverlay.Opacity = DimPercent / 100.0;
    }

    /// <summary>Sets the <see cref="Stretch"/> mode applied to both video and image layers.</summary>
    public void SetStretch(Stretch stretch)
    {
        _stretch = stretch;
        WallpaperMedia.Stretch = stretch;
        WallpaperImage.Stretch = stretch;
    }

    /// <summary>Pauses active video playback without clearing the loaded source.</summary>
    public void Pause()
    {
        if (!_isVideoActive || !IsPlaying) return;
        try
        {
            WallpaperMedia.Pause();
            IsPlaying = false;
        }
        catch { }
    }

    /// <summary>Resumes paused video playback.</summary>
    public void Resume()
    {
        if (!_isVideoActive || IsPlaying) return;
        try
        {
            WallpaperMedia.Play();
            IsPlaying = true;
        }
        catch { }
    }

    /// <summary>Stops playback and clears active video and image sources.</summary>
    public void Stop()
    {
        IsPlaying = false;
        _isVideoActive = false;

        try
        {
            WallpaperMedia.Stop();
            WallpaperMedia.Close();
            WallpaperMedia.Source = null;
        }
        catch { }

        WallpaperMedia.Visibility = Visibility.Collapsed;
        WallpaperImage.Source = null;
        WallpaperImage.Visibility = Visibility.Collapsed;
    }

    /// <summary>Stops media playback, detaches from <c>WorkerW</c>, and closes the window cleanly.</summary>
    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        void ShutdownOnUi()
        {
            Stop();
            DetachFromWorkerW();
            try { Close(); } catch { }
        }

        if (Dispatcher.CheckAccess())
        {
            ShutdownOnUi();
        }
        else
        {
            try { Dispatcher.Invoke(ShutdownOnUi); } catch { }
        }

        GC.SuppressFinalize(this);
    }

    private bool LoadVideoInternal(string filePath)
    {
        try
        {
            WallpaperImage.Source = null;
            WallpaperImage.Visibility = Visibility.Collapsed;

            WallpaperMedia.Stretch = _stretch;
            WallpaperMedia.Source = new Uri(filePath, UriKind.Absolute);
            SetVolume(VolumePercent);
            WallpaperMedia.Visibility = Visibility.Visible;
            WallpaperMedia.Play();

            _isVideoActive = true;
            IsPlaying = true;
            return true;
        }
        catch (Exception ex)
        {
            Stop();
            MediaFailed?.Invoke(this, ex.Message);
            return false;
        }
    }

    private bool LoadImageInternal(string filePath)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            WallpaperMedia.Visibility = Visibility.Collapsed;
            WallpaperImage.Stretch = _stretch;
            WallpaperImage.Source = bmp;
            WallpaperImage.Visibility = Visibility.Visible;

            _isVideoActive = false;
            IsPlaying = true;
            return true;
        }
        catch (Exception ex)
        {
            WallpaperImage.Source = null;
            WallpaperImage.Visibility = Visibility.Collapsed;
            MediaFailed?.Invoke(this, ex.Message);
            return false;
        }
    }

    private void WallpaperMedia_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (!_isVideoActive || _isDisposed) return;
        try
        {
            WallpaperMedia.Position = TimeSpan.Zero;
            WallpaperMedia.Play();
        }
        catch { }
    }

    private void WallpaperMedia_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        string message = e.ErrorException?.Message ?? "Wallpaper media failed to play.";
        string? failedPath = CurrentSourcePath;
        Stop();

        // Attempt static image fallback if the file is actually an image with a mismatched extension
        if (!string.IsNullOrWhiteSpace(failedPath) && File.Exists(failedPath) && LoadImageInternal(failedPath))
        {
            return;
        }

        MediaFailed?.Invoke(this, message);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING && !_isWorkerWAttached && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            pos.hwndInsertAfter = HWND_BOTTOM;
            pos.flags |= SWP_NOACTIVATE;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return IntPtr.Zero;
    }

    private void DetachFromWorkerW()
    {
        if (_hwnd != IntPtr.Zero && _isWorkerWAttached)
        {
            try
            {
                SetParent(_hwnd, IntPtr.Zero);
            }
            catch { }
            _isWorkerWAttached = false;
            _workerWHwnd = IntPtr.Zero;
        }
    }

    private static IntPtr FindOrSpawnWorkerW()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return IntPtr.Zero;

        SendMessageTimeout(progman, WM_SPAWN_WORKER, new IntPtr(0x0000000D), new IntPtr(0x00000001), SMTO_NORMAL, 1000, out _);

        IntPtr workerW = IntPtr.Zero;
        EnumWindows((topHandle, _) =>
        {
            IntPtr shellView = FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shellView != IntPtr.Zero)
            {
                workerW = FindWindowEx(IntPtr.Zero, topHandle, "WorkerW", null);
            }
            return true;
        }, IntPtr.Zero);

        if (workerW == IntPtr.Zero)
        {
            SendMessageTimeout(progman, WM_SPAWN_WORKER, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);
            IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                workerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            }
        }

        return workerW;
    }
}
