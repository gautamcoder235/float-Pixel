using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;

namespace FloatPixel.Views;

/// <summary>
/// Horizontal edge anchor positions for <see cref="GamerStripWindow"/>.
/// </summary>
public enum StripPosition
{
    TopLeft,
    TopCenter,
    TopRight
}

/// <summary>
/// Non-activating, click-through topmost telemetry strip for gaming and fullscreen overlays.
/// Uses <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOPMOST</c>.
/// </summary>
public partial class GamerStripWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const uint WDA_NONE = 0x00000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    private IntPtr _hwnd;
    private bool _showFps = true;
    private bool _showFrametime;
    private bool _showCpu = true;
    private bool _showGpu = true;
    private bool _showRam = true;
    private bool _showNetwork = true;
    private bool _showUpload;
    private bool _showClock = true;
    private bool _networkInBits;
    private string _timeFormat = "system";
    private Rect? _targetBoundsDip;
    private bool _hasAnimatedEntrance;
    private bool _isClosing;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

    /// <summary>Gets the active top-edge alignment of the telemetry strip.</summary>
    public StripPosition Position { get; private set; } = StripPosition.TopRight;

    /// <summary>Gets the configured strip opacity percentage (15–100).</summary>
    public int OpacityPercent { get; private set; } = 85;

    public GamerStripWindow()
    {
        InitializeComponent();
        SmoothReveal.RegisterGlobalPopupAnimations();
        SizeChanged += (_, _) => Reposition();
        Loaded += (_, _) =>
        {
            Reposition();
            PlayEntranceAnimation();
        };
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                _isClosing = false;
                if (IsLoaded && !_hasAnimatedEntrance)
                {
                    PlayEntranceAnimation();
                }
            }
            else
            {
                _hasAnimatedEntrance = false;
            }
        };
    }

    /// <summary>
    /// Smoothly slides, scales, and fades the telemetry strip into view.
    /// </summary>
    public void PlayEntranceAnimation()
    {
        if (_hasAnimatedEntrance) return;
        _hasAnimatedEntrance = true;
        _isClosing = false;

        if (SmoothReveal.ReduceMotion)
        {
            StripRoot.BeginAnimation(OpacityProperty, null);
            StripScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            StripScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            StripTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            StripRoot.Opacity = 1.0;
            StripScale.ScaleX = 1.0;
            StripScale.ScaleY = 1.0;
            StripTranslate.Y = 0.0;
            return;
        }

        var ease = new ExponentialEase { Exponent = 4.5, EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        var fadeDur = TimeSpan.FromMilliseconds(210);
        var moveDur = TimeSpan.FromMilliseconds(240);

        StripRoot.Opacity = 0.0;
        StripScale.ScaleX = 0.94;
        StripScale.ScaleY = 0.94;
        StripTranslate.Y = -12.0;

        var opAnim = new DoubleAnimation(0.0, 1.0, fadeDur) { EasingFunction = ease };
        var sxAnim = new DoubleAnimation(0.94, 1.0, moveDur) { EasingFunction = ease };
        var syAnim = new DoubleAnimation(0.94, 1.0, moveDur) { EasingFunction = ease };
        var yAnim = new DoubleAnimation(-12.0, 0.0, moveDur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(opAnim, 120);
        Timeline.SetDesiredFrameRate(sxAnim, 120);
        Timeline.SetDesiredFrameRate(syAnim, 120);
        Timeline.SetDesiredFrameRate(yAnim, 120);

        StripRoot.BeginAnimation(OpacityProperty, opAnim, HandoffBehavior.SnapshotAndReplace);
        StripScale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim, HandoffBehavior.SnapshotAndReplace);
        StripScale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim, HandoffBehavior.SnapshotAndReplace);
        StripTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Smoothly slides and fades the strip out before closing.
    /// </summary>
    public void CloseSmooth()
    {
        if (_isClosing) return;
        _isClosing = true;

        if (SmoothReveal.ReduceMotion || !IsVisible)
        {
            Close();
            return;
        }

        var easeIn = new ExponentialEase { Exponent = 3.5, EasingMode = EasingMode.EaseIn };
        easeIn.Freeze();
        var dur = TimeSpan.FromMilliseconds(160);

        var opAnim = new DoubleAnimation(0.0, dur) { EasingFunction = easeIn };
        var sxAnim = new DoubleAnimation(0.94, dur) { EasingFunction = easeIn };
        var syAnim = new DoubleAnimation(0.94, dur) { EasingFunction = easeIn };
        var yAnim = new DoubleAnimation(-10.0, dur) { EasingFunction = easeIn };
        Timeline.SetDesiredFrameRate(opAnim, 120);
        Timeline.SetDesiredFrameRate(sxAnim, 120);
        Timeline.SetDesiredFrameRate(syAnim, 120);
        Timeline.SetDesiredFrameRate(yAnim, 120);

        opAnim.Completed += (_, _) =>
        {
            try { Close(); } catch { }
        };

        StripRoot.BeginAnimation(OpacityProperty, opAnim, HandoffBehavior.SnapshotAndReplace);
        StripScale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim, HandoffBehavior.SnapshotAndReplace);
        StripScale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim, HandoffBehavior.SnapshotAndReplace);
        StripTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim, HandoffBehavior.SnapshotAndReplace);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOPMOST);
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>
    /// Parses a string strip position ("TopLeft", "TopCenter", "TopRight") into <see cref="StripPosition"/>.
    /// </summary>
    public static StripPosition ParsePosition(string? position)
    {
        if (string.IsNullOrWhiteSpace(position)) return StripPosition.TopRight;
        return position.Trim().ToLowerInvariant() switch
        {
            "topleft" or "left" => StripPosition.TopLeft,
            "topcenter" or "center" => StripPosition.TopCenter,
            _ => StripPosition.TopRight
        };
    }

    /// <summary>
    /// Configures strip layout, opacity, surface style, and visible OverlayItem telemetry pills.
    /// </summary>
    public void Configure(
        StripPosition position,
        int opacityPercent = 85,
        bool showFps = true,
        bool showFrametime = false,
        bool showCpu = true,
        bool showGpu = true,
        bool showRam = true,
        bool showNetwork = true,
        bool showUpload = false,
        bool showClock = true,
        bool networkInBits = false,
        string timeFormat = "system",
        bool glassSurface = false)
    {
        Position = position;
        OpacityPercent = Math.Clamp(opacityPercent, 15, 100);
        _showFps = showFps;
        _showFrametime = showFrametime;
        _showCpu = showCpu;
        _showGpu = showGpu;
        _showRam = showRam;
        _showNetwork = showNetwork;
        _showUpload = showUpload;
        _showClock = showClock;
        _networkInBits = networkInBits;
        _timeFormat = string.IsNullOrWhiteSpace(timeFormat) ? "system" : timeFormat;

        StripShell.Opacity = OpacityPercent / 100.0;
        var bgKey = glassSurface ? "IslandGlassBrush" : "IslandSurfaceBrush";
        if (TryFindResource(bgKey) is Brush surfaceBrush)
        {
            StripShell.Background = surfaceBrush;
        }

        SetSegmentVisible(FpsPair, _showFps);
        SetSegmentVisible(FrametimeText, _showFrametime);
        FrametimeText.Margin = _showFps ? new Thickness(6, 0, 0, 0) : new Thickness(0);
        SetSegmentVisible(FpsSegment, _showFps || _showFrametime);

        SetSegmentVisible(CpuSegment, _showCpu);
        SetSegmentVisible(GpuSegment, _showGpu);
        SetSegmentVisible(RamSegment, _showRam);

        SetSegmentVisible(NetSegment, _showNetwork);
        SetSegmentVisible(NetUpText, _showNetwork && _showUpload);

        SetSegmentVisible(ClockSegment, _showClock);

        UpdateSegmentDividers();
        Reposition();
    }

    private void SetSegmentVisible(UIElement segment, bool show)
    {
        var target = show ? Visibility.Visible : Visibility.Collapsed;
        if (segment.Visibility == target) return;

        segment.Visibility = target;
        if (show && IsLoaded && IsVisible)
        {
            SmoothReveal.FadeIn(segment, 0, 170);
        }
    }

    /// <summary>
    /// Overload accepting a string strip position name ("TopLeft", "TopCenter", "TopRight").
    /// </summary>
    public void Configure(
        string? position,
        int opacityPercent = 85,
        bool showFps = true,
        bool showFrametime = false,
        bool showCpu = true,
        bool showGpu = true,
        bool showRam = true,
        bool showNetwork = true,
        bool showUpload = false,
        bool showClock = true,
        bool networkInBits = false,
        string timeFormat = "system",
        bool glassSurface = false)
    {
        Configure(
            ParsePosition(position),
            opacityPercent,
            showFps,
            showFrametime,
            showCpu,
            showGpu,
            showRam,
            showNetwork,
            showUpload,
            showClock,
            networkInBits,
            timeFormat,
            glassSurface);
    }

    /// <summary>Updates only the strip's top-edge horizontal anchor.</summary>
    public void SetPosition(StripPosition position)
    {
        Position = position;
        Reposition();
    }

    /// <summary>Updates only the strip's opacity percentage (15–100).</summary>
    public void SetOpacity(int opacityPercent)
    {
        OpacityPercent = Math.Clamp(opacityPercent, 15, 100);
        StripShell.Opacity = OpacityPercent / 100.0;
    }

    /// <summary>Optionally overrides the target screen bounds in DIPs (null uses primary WorkArea).</summary>
    public void SetTargetBoundsDip(Rect? boundsDip)
    {
        _targetBoundsDip = boundsDip;
        Reposition();
    }

    /// <summary>Applies <c>WDA_EXCLUDEFROMCAPTURE</c> when enabled.</summary>
    public void SetHideFromCaptures(bool hide)
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            SetWindowDisplayAffinity(_hwnd, hide ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }
        catch
        {
            // Older Windows builds may reject display affinity changes; ignore safely.
        }
    }

    /// <summary>
    /// Updates all displayed telemetry values using primitive metrics.
    /// </summary>
    public void UpdateTelemetry(
        double fpsEstimate,
        double frametimeMs,
        double cpuPercent,
        double gpuPercent,
        double ramPercent,
        double downloadBytesPerSec,
        double uploadBytesPerSec,
        DateTime? now = null)
    {
        if (_showFps)
        {
            FpsValueText.Text = fpsEstimate > 0.5 ? $"{Math.Round(fpsEstimate):0}" : "--";
        }

        if (_showFrametime)
        {
            double effectiveMs = frametimeMs > 0.01
                ? frametimeMs
                : (fpsEstimate > 0.5 ? 1000.0 / fpsEstimate : 0);
            FrametimeText.Text = effectiveMs > 0.01 ? $"{effectiveMs:0.0} ms" : "-- ms";
        }

        if (_showCpu)
        {
            CpuValueText.Text = $"{Math.Clamp(Math.Round(cpuPercent), 0, 100):0}%";
        }

        if (_showGpu)
        {
            GpuValueText.Text = $"{Math.Clamp(Math.Round(gpuPercent), 0, 100):0}%";
        }

        if (_showRam)
        {
            RamValueText.Text = $"{Math.Clamp(Math.Round(ramPercent), 0, 100):0}%";
        }

        if (_showNetwork)
        {
            NetDownText.Text = $"↓ {FormatRate(downloadBytesPerSec, _networkInBits)}";
            if (_showUpload)
            {
                NetUpText.Text = $"↑ {FormatRate(uploadBytesPerSec, _networkInBits)}";
            }
        }

        if (_showClock)
        {
            var dt = now ?? DateTime.Now;
            ClockText.Text = FormatClock(dt, _timeFormat);
        }
    }

    /// <summary>
    /// Convenience overload consuming a <see cref="SystemMetricsSnapshot"/> from FloatPixel.Core.
    /// </summary>
    public void UpdateFromSnapshot(
        SystemMetricsSnapshot snapshot,
        double fpsEstimate = 0,
        double frametimeMs = 0,
        DateTime? now = null)
    {
        UpdateTelemetry(
            fpsEstimate,
            frametimeMs,
            snapshot.CpuPercent,
            snapshot.GpuPercent,
            snapshot.RamPercent,
            snapshot.DownloadBytesPerSec,
            snapshot.UploadBytesPerSec,
            now);
    }

    /// <summary>
    /// Repositions the strip along the top edge of the target screen bounds / WorkArea.
    /// </summary>
    public void Reposition()
    {
        var area = _targetBoundsDip ?? SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        if (width <= 0) width = 280;

        Top = area.Top + 4;
        Left = Position switch
        {
            StripPosition.TopLeft => area.Left + 8,
            StripPosition.TopCenter => area.Left + (area.Width - width) / 2.0,
            _ => area.Right - width - 8
        };
    }

    private void UpdateSegmentDividers()
    {
        FrameworkElement[] segments = [FpsSegment, CpuSegment, GpuSegment, RamSegment, NetSegment, ClockSegment];
        FrameworkElement[] dividers = [DivAfterFps, DivAfterCpu, DivAfterGpu, DivAfterRam, DivAfterNet];

        for (int i = 0; i < dividers.Length; i++)
        {
            bool currentVisible = segments[i].Visibility == Visibility.Visible;
            bool anyFollowingVisible = false;
            for (int j = i + 1; j < segments.Length; j++)
            {
                if (segments[j].Visibility == Visibility.Visible)
                {
                    anyFollowingVisible = true;
                    break;
                }
            }
            dividers[i].Visibility = (currentVisible && anyFollowingVisible) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static string FormatRate(double bytesPerSec, bool inBits)
    {
        double value = Math.Max(0, bytesPerSec) * (inBits ? 8.0 : 1.0);
        string[] units = inBits ? ["bps", "Kbps", "Mbps", "Gbps"] : ["B/s", "KB/s", "MB/s", "GB/s"];
        int idx = 0;
        while (value >= 1024.0 && idx < units.Length - 1)
        {
            value /= 1024.0;
            idx++;
        }
        return idx == 0 ? $"{value:0} {units[idx]}" : $"{value:0.0} {units[idx]}";
    }

    private static string FormatClock(DateTime dt, string timeFormat) =>
        timeFormat.ToLowerInvariant() switch
        {
            "12h" => dt.ToString("h:mm tt", CultureInfo.CurrentCulture),
            "24h" => dt.ToString("HH:mm", CultureInfo.CurrentCulture),
            _ => dt.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture)
        };
}
