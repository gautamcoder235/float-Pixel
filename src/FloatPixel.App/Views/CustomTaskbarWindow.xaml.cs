using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Motion;
using FloatPixel.Core.Services;
using FloatPixel.Core.Settings;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using MenuItem = System.Windows.Controls.MenuItem;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace FloatPixel.Views;

/// <summary>
/// Fluid macOS/NotchPixel-style bottom dock taskbar replacement positioned at the bottom edge of
/// <see cref="SystemParameters.WorkArea"/>. Uses <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE</c> with
/// 60-240Hz GPU spring magnification, cached Win32/UWP app icons, and smooth auto-hide.
/// </summary>
public partial class CustomTaskbarWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const byte VK_LWIN = 0x5B;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private const double SlotPitchDip = 38.0;
    private const double DockIconTileSizeDip = 34.0;
    private const double DockMaxScaleBoost = 0.42;
    private const double DockMaxLiftDip = 8.0;
    private const double DockInfluenceSlots = 2.35;
    private const double DockSpreadStrength = 7.5;
    private const double AutoHideCollapsedOffsetY = 62.0;
    private const int MaxExeIconCacheSize = 128;

    private static readonly SpringSpec DockWaveSpringSpec = new(480.0, 38.0);
    private static readonly SpringSpec DockBounceSpringSpec = new(360.0, 21.0);
    private static readonly SpringSpec TooltipPosSpringSpec = new(440.0, 38.0);
    private static readonly SpringSpec TooltipFadeSpringSpec = new(360.0, 34.0);

    private sealed class DockItemState
    {
        public IntPtr Hwnd { get; init; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public bool IsMinimized { get; set; }
        public required Border Container { get; init; }
        public required Border IconTile { get; init; }
        public required Image AppIconImage { get; init; }
        public required System.Windows.Shapes.Path FallbackGlyph { get; init; }
        public required Border ActiveIndicator { get; init; }
        public required ScaleTransform ScaleTransform { get; init; }
        public required TranslateTransform TranslateTransform { get; init; }
        public required SpringChannel ScaleSpring { get; init; }
        public required SpringChannel LiftSpring { get; init; }
        public required SpringChannel SpreadSpring { get; init; }
        public required SpringChannel BounceSpring { get; init; }
        public required MenuItem SwitchMenuItem { get; init; }
        public required MenuItem MinimizeMenuItem { get; init; }
        public required MenuItem CloseMenuItem { get; init; }
    }

    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly WindowEnumeratorService _windowService = new();
    private readonly List<DockItemState> _dockItems = new();
    private readonly Dictionary<IntPtr, ImageSource?> _hwndIconCache = new();
    private readonly Dictionary<string, ImageSource> _exeIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<IntPtr> _pendingIconLoads = new();
    private double[] _waveWeights = new double[32];
    private double[] _waveCenters = new double[32];

    private readonly SpringChannel _dockCollapseSpring = new(0.0);
    private readonly SpringChannel _dockOpacitySpring = new(1.0);
    private readonly SpringChannel _tooltipXSpring = new(0.0);
    private readonly SpringChannel _tooltipYSpring = new(0.0);
    private readonly SpringChannel _tooltipOpacitySpring = new(0.0);
    private readonly SpringChannel _tooltipScaleSpring = new(0.95);

    private IntPtr _hwnd;
    private IntPtr _activeHwnd;
    private bool _autoHide;
    private bool _isAutoHidden;
    private bool _isContextMenuOpen;
    private bool _showTray = true;
    private bool _glassSurface;
    private bool _reduceMotion;
    private bool _isStripHovered;
    private bool _isRenderLoopActive;
    private int _hoveredIndex = -1;
    private double _cursorStripX;
    private long _lastRenderTimestamp;

    private string _timeFormat = "system";
    private string _closeLabel = "Close window";
    private string _switchLabel = "Switch to";
    private string _minimizeLabel = "Minimize";
    private Rect? _targetBoundsDip;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    /// <summary>Raised when the user clicks the Start button.</summary>
    public event EventHandler? StartClicked;

    /// <summary>Raised when the user clicks an open window dock icon to focus/restore it.</summary>
    public event EventHandler<IntPtr>? WindowClicked;

    /// <summary>Raised when the user requests minimizing an open window.</summary>
    public event EventHandler<IntPtr>? WindowMinimizeRequested;

    /// <summary>Raised when the user requests closing an open window.</summary>
    public event EventHandler<IntPtr>? WindowCloseRequested;

    /// <summary>Raised when the user clicks the Now Playing mini pill.</summary>
    public event EventHandler? MediaClicked;

    /// <summary>Raised when the user clicks the Focus Timer badge.</summary>
    public event EventHandler? FocusTimerClicked;

    /// <summary>Raised when the user clicks the Settings gear button.</summary>
    public event EventHandler? SettingsClicked;

    /// <summary>Gets whether auto-hide behavior is currently enabled.</summary>
    public bool AutoHideEnabled => _autoHide;

    /// <summary>Gets or sets whether reduced motion is enforced for dock animations.</summary>
    public bool ReduceMotion
    {
        get => _reduceMotion;
        set
        {
            _reduceMotion = value;
            if (value)
            {
                SnapAllDockItemsToRest();
                HideFloatingTooltip(snap: true);
            }
        }
    }

    public CustomTaskbarWindow()
    {
        InitializeComponent();

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock(DateTime.Now, _timeFormat);
        _clockTimer.Start();

        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            if (_autoHide && !IsPointerInsideDock() && !_isContextMenuOpen)
            {
                SetDockCollapsed(true);
            }
        };

        SizeChanged += (_, _) => Reposition();
        Loaded += (_, _) =>
        {
            RefreshReduceMotionPreference();
            UpdateClock(DateTime.Now, _timeFormat);
            Reposition();
            if (_autoHide && !IsPointerInsideDock())
            {
                SetDockCollapsed(true, snap: true);
            }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRenderLoop();
        _clockTimer.Stop();
        _autoHideTimer.Stop();
        _hwndIconCache.Clear();
        _exeIconCache.Clear();
        _pendingIconLoads.Clear();
        base.OnClosed(e);
    }

    /// <summary>
    /// Configures AutoHide, tray visibility, surface style, and clock format.
    /// </summary>
    public void Configure(
        bool autoHide = false,
        bool showTray = true,
        bool glassSurface = false,
        string timeFormat = "system")
    {
        _autoHide = autoHide;
        _showTray = showTray;
        _glassSurface = glassSurface;
        _timeFormat = string.IsNullOrWhiteSpace(timeFormat) ? "system" : timeFormat;

        RefreshReduceMotionPreference();
        ApplyLayoutAndVisibility();
    }

    /// <summary>
    /// Applies current visibility, surface brush, auto-hide, and window positioning.
    /// </summary>
    public void ApplyLayoutAndVisibility()
    {
        var bgKey = _glassSurface ? "IslandGlassBrush" : "IslandSurfaceBrush";
        if (TryFindResource(bgKey) is Brush surfaceBrush)
        {
            DockBackdrop.Background = surfaceBrush;
        }

        TrayCluster.Visibility = _showTray ? Visibility.Visible : Visibility.Collapsed;
        UpdateClock(DateTime.Now, _timeFormat);

        if (!_autoHide)
        {
            _autoHideTimer.Stop();
            SetDockCollapsed(false, snap: _reduceMotion);
        }
        else if (!IsPointerInsideDock() && !_isContextMenuOpen)
        {
            SetDockCollapsed(true, snap: _reduceMotion);
        }

        Reposition();
    }

    /// <summary>Toggles only the AutoHide option.</summary>
    public void SetAutoHide(bool autoHide)
    {
        Configure(autoHide, _showTray, _glassSurface, _timeFormat);
    }

    /// <summary>Optionally overrides target screen WorkArea in DIPs.</summary>
    public void SetTargetBoundsDip(Rect? workAreaDip)
    {
        _targetBoundsDip = workAreaDip;
        Reposition();
    }

    /// <summary>
    /// Applies localized strings to Start, Settings, Now Playing, Focus Timer, and window context items.
    /// </summary>
    public void ApplyLocalization(LocalizationService loc)
    {
        ArgumentNullException.ThrowIfNull(loc);

        StartLabelText.Text = loc.T("Start");
        StartBtn.ToolTip = loc.T("Start");
        SettingsBtn.ToolTip = loc.T("Settings");
        FocusBadgeBtn.ToolTip = loc.T("Focus timer");
        NoWindowsText.Text = loc.T("No open windows");

        string closeLoc = loc.T("Close");
        string switchLoc = loc.T("Switch");
        string minLoc = loc.T("Minimize");
        _closeLabel = string.IsNullOrWhiteSpace(closeLoc) ? "Close window" : closeLoc;
        _switchLabel = string.IsNullOrWhiteSpace(switchLoc) ? "Switch to" : switchLoc;
        _minimizeLabel = string.IsNullOrWhiteSpace(minLoc) ? "Minimize" : minLoc;

        foreach (var item in _dockItems)
        {
            UpdateMenuItemLabel(item.SwitchMenuItem, _switchLabel);
            UpdateMenuItemLabel(item.MinimizeMenuItem, _minimizeLabel);
            UpdateMenuItemLabel(item.CloseMenuItem, _closeLabel);
        }

        if (MediaMiniTitle.Tag is not string activeTitle || string.IsNullOrWhiteSpace(activeTitle))
        {
            MediaMiniTitle.Text = loc.T("Nothing playing");
        }
        UpdateClock(DateTime.Now, _timeFormat);
    }

    /// <summary>
    /// Updates the live open windows dock from an enumerated list of <c>(Hwnd, Title)</c> pairs.
    /// </summary>
    public void UpdateWindows(IReadOnlyList<(IntPtr Hwnd, string Title)> windows, IntPtr activeHwnd = default)
    {
        ArgumentNullException.ThrowIfNull(windows);

        _activeHwnd = activeHwnd;
        NoWindowsText.Visibility = windows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        WindowsScrollViewer.Visibility = windows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (HwndSequenceMatches(_dockItems, windows))
        {
            for (int i = 0; i < windows.Count; i++)
            {
                var (hwnd, rawTitle) = windows[i];
                string title = NormalizeTitle(rawTitle);
                bool isActive = activeHwnd != IntPtr.Zero && hwnd == activeHwnd;
                bool isMinimized = !isActive && _windowService.IsWindowMinimized(hwnd);
                UpdateDockItemState(_dockItems[i], title, isActive, isMinimized);
            }

            if (_hoveredIndex >= 0 && _hoveredIndex < _dockItems.Count)
            {
                UpdateFloatingTooltipContent(_dockItems[_hoveredIndex]);
            }
            return;
        }

        var activeHwndSet = new HashSet<IntPtr>(windows.Count);
        foreach (var (hwnd, _) in windows)
        {
            activeHwndSet.Add(hwnd);
        }

        // Prune closed HWNDs from icon caches to prevent unbounded growth or HWND reuse staleness.
        if (_hwndIconCache.Count > 0)
        {
            foreach (var key in _hwndIconCache.Keys.Where(k => !activeHwndSet.Contains(k)).ToList())
            {
                _hwndIconCache.Remove(key);
            }
        }
        _pendingIconLoads.RemoveWhere(k => !activeHwndSet.Contains(k));

        // Reuse existing DockItemState instances by HWND so icons and spring animations survive reorders.
        var existingByHwnd = new Dictionary<IntPtr, DockItemState>(_dockItems.Count);
        foreach (var existing in _dockItems)
        {
            existingByHwnd[existing.Hwnd] = existing;
        }

        _dockItems.Clear();
        WindowsStripPanel.Children.Clear();

        foreach (var (hwnd, rawTitle) in windows)
        {
            string title = NormalizeTitle(rawTitle);
            bool isActive = activeHwnd != IntPtr.Zero && hwnd == activeHwnd;
            bool isMinimized = !isActive && _windowService.IsWindowMinimized(hwnd);

            DockItemState item;
            if (existingByHwnd.TryGetValue(hwnd, out var reused))
            {
                item = reused;
                UpdateDockItemState(item, title, isActive, isMinimized);
            }
            else
            {
                item = BuildDockItem(hwnd, title, isActive, isMinimized);
                EnsureWindowIconLoaded(item);
            }

            _dockItems.Add(item);
            WindowsStripPanel.Children.Add(item.Container);
        }

        if (_dockItems.Count == 0)
        {
            _hoveredIndex = -1;
            HideFloatingTooltip(snap: _reduceMotion);
        }
        else if (_isStripHovered)
        {
            UpdateHoveredIndexFromCursor();
        }

        Reposition();
    }

    /// <summary>
    /// Updates the Now Playing mini pill with track metadata and optional album artwork.
    /// </summary>
    public void UpdateNowPlaying(string? title, string? artist, bool isPlaying, ImageSource? albumArt = null)
    {
        bool hasTrack = !string.IsNullOrWhiteSpace(title);
        MediaMiniTitle.Tag = hasTrack ? title : null;

        if (hasTrack)
        {
            MediaMiniTitle.Text = string.IsNullOrWhiteSpace(artist) ? title! : $"{title} — {artist}";
            MediaPillBtn.ToolTip = MediaMiniTitle.Text;
            MediaPlayingDot.Visibility = isPlaying ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            MediaMiniTitle.Text = "Nothing playing";
            MediaPillBtn.ToolTip = null;
            MediaPlayingDot.Visibility = Visibility.Collapsed;
        }

        if (albumArt is not null)
        {
            MediaMiniArt.Source = albumArt;
            MediaMiniArt.Visibility = Visibility.Visible;
            MediaFallbackIcon.Visibility = Visibility.Collapsed;
        }
        else
        {
            MediaMiniArt.Source = null;
            MediaMiniArt.Visibility = Visibility.Collapsed;
            MediaFallbackIcon.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Updates the Focus Timer badge countdown display and active state styling.
    /// </summary>
    public void UpdateFocusTimer(int remainingSeconds, bool isRunning, bool isBreak = false)
    {
        int clamped = Math.Max(0, remainingSeconds);
        var ts = TimeSpan.FromSeconds(clamped);
        FocusTimeText.Text = ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";

        string iconBrushKey = isRunning
            ? (isBreak ? "AccentBlueBrush" : "ActiveAccentBrush")
            : "TextMutedBrush";
        if (TryFindResource(iconBrushKey) is Brush iconBrush)
        {
            FocusIconPath.Stroke = iconBrush;
        }

        string textBrushKey = isRunning ? "TextPrimaryBrush" : "TextSecondaryBrush";
        if (TryFindResource(textBrushKey) is Brush textBrush)
        {
            FocusTimeText.Foreground = textBrush;
        }
    }

    /// <summary>
    /// Updates the localized date and clock display.
    /// </summary>
    public void UpdateClock(DateTime now, string? timeFormat = null, CultureInfo? culture = null, bool showAmPm = true, bool showSeconds = false, string? dateFormat = null)
    {
        var ci = culture ?? CultureInfo.CurrentCulture;
        string fmt = string.IsNullOrWhiteSpace(timeFormat) ? _timeFormat : timeFormat;
        bool use24h = string.Equals(fmt, "24h", StringComparison.OrdinalIgnoreCase) ||
                      (!string.Equals(fmt, "12h", StringComparison.OrdinalIgnoreCase) &&
                       !ci.DateTimeFormat.ShortTimePattern.Contains('t'));

        string timePattern = use24h
            ? (showSeconds ? "HH:mm:ss" : "HH:mm")
            : (showAmPm ? (showSeconds ? "h:mm:ss tt" : "h:mm tt") : (showSeconds ? "h:mm:ss" : "h:mm"));

        ClockTimeText.Text = now.ToString(timePattern, ci);
        string df = string.IsNullOrWhiteSpace(dateFormat) ? "ddd, MMM d" : dateFormat;
        try { ClockDateText.Text = now.ToString(df, ci); }
        catch { ClockDateText.Text = now.ToString("ddd, MMM d", ci); }
    }

    /// <summary>
    /// Docks the bar centered along the bottom edge of the target WorkArea.
    /// </summary>
    public void Reposition()
    {
        var area = _targetBoundsDip ?? SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double height = ActualHeight > 0 ? ActualHeight : 92;
        if (width <= 0) width = 460;

        Left = area.Left + (area.Width - width) / 2.0;
        Top = area.Bottom - height;
    }

    /// <summary>
    /// Opens the Windows Start menu via <c>keybd_event(VK_LWIN)</c>.
    /// </summary>
    public void OpenStartMenu()
    {
        try
        {
            keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch
        {
            // Ignore synthetic input failures under restricted sessions.
        }
    }

    private DockItemState BuildDockItem(IntPtr hwnd, string title, bool isActive, bool isMinimized)
    {
        var container = new Border
        {
            Width = SlotPitchDip,
            Height = 38,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Tag = hwnd,
            ClipToBounds = false,
            VerticalAlignment = VerticalAlignment.Bottom
        };

        var scaleTransform = new ScaleTransform(1.0, 1.0);
        var translateTransform = new TranslateTransform(0.0, 0.0);
        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(scaleTransform);
        transformGroup.Children.Add(translateTransform);

        var iconTile = new Border
        {
            Width = DockIconTileSizeDip,
            Height = DockIconTileSizeDip,
            CornerRadius = (CornerRadius)FindResource("RadiusTab"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 0, 0),
            RenderTransformOrigin = new Point(0.5, 0.88),
            RenderTransform = transformGroup
        };

        var iconStack = new Grid();
        var appImage = new Image
        {
            Width = 22,
            Height = 22,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
            Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(appImage, BitmapScalingMode.HighQuality);

        var fallbackPath = new System.Windows.Shapes.Path
        {
            Width = 15,
            Height = 15,
            Stretch = Stretch.Uniform,
            Stroke = TryFindResource("TextSecondaryBrush") as Brush,
            StrokeThickness = 1.75,
            Data = TryFindResource("Lucide_LayoutGrid") as Geometry,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        iconStack.Children.Add(fallbackPath);
        iconStack.Children.Add(appImage);
        iconTile.Child = iconStack;

        var activeIndicator = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 0),
            IsHitTestVisible = false
        };

        var slotLayout = new Grid { ClipToBounds = false };
        slotLayout.Children.Add(iconTile);
        slotLayout.Children.Add(activeIndicator);
        container.Child = slotLayout;

        var menu = new ContextMenu();
        var switchItem = BuildMenuItem(_switchLabel, "Lucide_LayoutGrid", () => WindowClicked?.Invoke(this, hwnd));
        var minimizeItem = BuildMenuItem(_minimizeLabel, "Lucide_Minus", () => TriggerMinimizeWindow(hwnd));
        var closeItem = BuildMenuItem(_closeLabel, "Lucide_X", () => WindowCloseRequested?.Invoke(this, hwnd));
        menu.Items.Add(switchItem);
        menu.Items.Add(minimizeItem);
        menu.Items.Add(closeItem);

        container.ContextMenu = menu;
        container.ContextMenuOpening += (_, _) => _isContextMenuOpen = true;
        container.ContextMenuClosing += (_, _) =>
        {
            _isContextMenuOpen = false;
            if (_autoHide && !IsPointerInsideDock())
            {
                _autoHideTimer.Stop();
                _autoHideTimer.Start();
            }
        };

        var state = new DockItemState
        {
            Hwnd = hwnd,
            Title = title,
            IsActive = isActive,
            IsMinimized = isMinimized,
            Container = container,
            IconTile = iconTile,
            AppIconImage = appImage,
            FallbackGlyph = fallbackPath,
            ActiveIndicator = activeIndicator,
            ScaleTransform = scaleTransform,
            TranslateTransform = translateTransform,
            ScaleSpring = new SpringChannel(1.0),
            LiftSpring = new SpringChannel(0.0),
            SpreadSpring = new SpringChannel(0.0),
            BounceSpring = new SpringChannel(0.0),
            SwitchMenuItem = switchItem,
            MinimizeMenuItem = minimizeItem,
            CloseMenuItem = closeItem
        };

        UpdateDockItemState(state, title, isActive, isMinimized);

        if (_hwndIconCache.TryGetValue(hwnd, out var cachedIcon) && cachedIcon is not null)
        {
            ApplyIconToItem(state, cachedIcon);
        }

        container.MouseEnter += (_, _) =>
        {
            if (!state.IsActive && TryFindResource("TileHoverBrush") is Brush hoverBrush)
            {
                state.IconTile.Background = hoverBrush;
            }
            if (TryFindResource("DividerBrush") is Brush hoverBorder)
            {
                state.IconTile.BorderBrush = hoverBorder;
            }
        };

        container.MouseLeave += (_, _) =>
        {
            ApplyItemSurfaceStyle(state);
        };

        container.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!_reduceMotion)
            {
                state.BounceSpring.Impulse(42.0);
                EnsureRenderLoop();
            }

            if (state.IsActive || _windowService.GetForegroundWindowHandle() == hwnd)
            {
                if (!state.IsMinimized && !_windowService.IsWindowMinimized(hwnd))
                {
                    TriggerMinimizeWindow(hwnd);
                    return;
                }
            }
            WindowClicked?.Invoke(this, hwnd);
        };

        container.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                WindowCloseRequested?.Invoke(this, hwnd);
            }
        };

        return state;
    }

    private void UpdateDockItemState(DockItemState state, string title, bool isActive, bool isMinimized)
    {
        state.Title = title;
        state.IsActive = isActive;
        state.IsMinimized = isMinimized;

        ApplyItemSurfaceStyle(state);

        double iconOpacity = isMinimized ? 0.56 : 1.0;
        state.AppIconImage.Opacity = iconOpacity;
        state.FallbackGlyph.Opacity = iconOpacity;

        if (isActive)
        {
            state.ActiveIndicator.Width = 12;
            state.ActiveIndicator.Height = 3;
            state.ActiveIndicator.CornerRadius = new CornerRadius(1.5);
            state.ActiveIndicator.Background = TryFindResource("ActiveAccentBrush") as Brush;
            state.ActiveIndicator.Opacity = 1.0;
        }
        else
        {
            state.ActiveIndicator.Width = 4;
            state.ActiveIndicator.Height = 3;
            state.ActiveIndicator.CornerRadius = new CornerRadius(1.5);
            state.ActiveIndicator.Background = TryFindResource("TextMutedBrush") as Brush;
            state.ActiveIndicator.Opacity = isMinimized ? 0.45 : 0.78;
        }
    }

    private void ApplyItemSurfaceStyle(DockItemState state)
    {
        if (state.IsActive)
        {
            state.IconTile.Background = TryFindResource("TileActiveBlueBrush") as Brush;
            state.IconTile.BorderBrush = TryFindResource("AgentCardBorderBrush") as Brush;
        }
        else if (state.Container.IsMouseOver)
        {
            state.IconTile.Background = TryFindResource("TileHoverBrush") as Brush;
            state.IconTile.BorderBrush = TryFindResource("DividerBrush") as Brush;
        }
        else
        {
            state.IconTile.Background = TryFindResource("TileSurfaceBrush") as Brush;
            state.IconTile.BorderBrush = TryFindResource("SurfaceSubtleBorderBrush") as Brush;
        }
    }

    private MenuItem BuildMenuItem(string label, string lucideKey, Action onClick)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (TryFindResource(lucideKey) is Geometry geo)
        {
            panel.Children.Add(new System.Windows.Shapes.Path
            {
                Width = 11,
                Height = 11,
                Stretch = Stretch.Uniform,
                Stroke = TryFindResource("TextMutedBrush") as Brush,
                StrokeThickness = 1.8,
                Data = geo,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        panel.Children.Add(new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center
        });

        var item = new MenuItem { Header = panel };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static void UpdateMenuItemLabel(MenuItem menuItem, string label)
    {
        if (menuItem.Header is StackPanel panel &&
            panel.Children.Count > 0 &&
            panel.Children[^1] is TextBlock textBlock)
        {
            textBlock.Text = label;
        }
    }

    private void TriggerMinimizeWindow(IntPtr hwnd)
    {
        _windowService.MinimizeWindow(hwnd);
        var item = _dockItems.FirstOrDefault(d => d.Hwnd == hwnd);
        if (item is not null)
        {
            UpdateDockItemState(item, item.Title, isActive: false, isMinimized: true);
        }
        WindowMinimizeRequested?.Invoke(this, hwnd);
    }

    private void EnsureWindowIconLoaded(DockItemState item)
    {
        IntPtr hwnd = item.Hwnd;
        if (_hwndIconCache.TryGetValue(hwnd, out var existing))
        {
            if (existing is not null)
            {
                ApplyIconToItem(item, existing);
            }
            return;
        }

        if (!_pendingIconLoads.Add(hwnd)) return;

        _ = Task.Run(() =>
        {
            ImageSource? resolved = null;
            try
            {
                string exePath = _windowService.GetWindowExecutablePath(hwnd);
                var handle = _windowService.ExtractWindowIconHandle(hwnd, desiredSize: 48);
                if (handle.Handle != IntPtr.Zero)
                {
                    try
                    {
                        var bmp = Imaging.CreateBitmapSourceFromHIcon(
                            handle.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        bmp.Freeze();
                        resolved = bmp;
                    }
                    finally
                    {
                        if (handle.OwnsHandle)
                        {
                            WindowEnumeratorService.DestroyIconHandle(handle.Handle);
                        }
                    }
                }

                if (resolved is not null && !string.IsNullOrWhiteSpace(exePath))
                {
                    lock (_exeIconCache)
                    {
                        if (_exeIconCache.Count >= MaxExeIconCacheSize)
                        {
                            _exeIconCache.Clear();
                        }
                        _exeIconCache.TryAdd(exePath, resolved);
                    }
                }
                else if (resolved is null && !string.IsNullOrWhiteSpace(exePath))
                {
                    lock (_exeIconCache)
                    {
                        _exeIconCache.TryGetValue(exePath, out resolved);
                    }
                }
            }
            catch
            {
                // Keep fallback Lucide icon on extraction failures.
            }

            Dispatcher.InvokeAsync(() =>
            {
                _pendingIconLoads.Remove(hwnd);
                var targetItem = _dockItems.FirstOrDefault(d => d.Hwnd == hwnd);
                if (targetItem is null) return;

                _hwndIconCache[hwnd] = resolved;
                if (resolved is not null)
                {
                    ApplyIconToItem(targetItem, resolved);
                }
            }, DispatcherPriority.Background);
        });
    }

    private static void ApplyIconToItem(DockItemState item, ImageSource icon)
    {
        item.AppIconImage.Source = icon;
        item.AppIconImage.Visibility = Visibility.Visible;
        item.FallbackGlyph.Visibility = Visibility.Collapsed;
    }

    private void WindowsStripPanel_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isStripHovered = true;
        _cursorStripX = e.GetPosition(WindowsStripPanel).X;
        UpdateHoveredIndexFromCursor();
        EnsureRenderLoop();
    }

    private void WindowsStripPanel_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isStripHovered = false;
        _hoveredIndex = -1;
        HideFloatingTooltip(snap: _reduceMotion);
        EnsureRenderLoop();
    }

    private void WindowsScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (WindowsScrollViewer.ScrollableWidth <= 0) return;
        double targetOffset = Math.Clamp(
            WindowsScrollViewer.HorizontalOffset - e.Delta * 0.45,
            0.0,
            WindowsScrollViewer.ScrollableWidth);
        WindowsScrollViewer.ScrollToHorizontalOffset(targetOffset);
        e.Handled = true;
    }

    private void UpdateHoveredIndexFromCursor()
    {
        if (!_isStripHovered || _dockItems.Count == 0)
        {
            _hoveredIndex = -1;
            HideFloatingTooltip(snap: _reduceMotion);
            return;
        }

        int idx = Math.Clamp((int)Math.Floor(_cursorStripX / SlotPitchDip), 0, _dockItems.Count - 1);
        if (idx != _hoveredIndex)
        {
            _hoveredIndex = idx;
            UpdateFloatingTooltipContent(_dockItems[idx]);
        }
        else if (FloatingTooltipBorder.Visibility != Visibility.Visible)
        {
            UpdateFloatingTooltipContent(_dockItems[idx]);
        }
    }

    private void UpdateFloatingTooltipContent(DockItemState item)
    {
        FloatingTooltipText.Text = item.Title;
        FloatingTooltipActiveDot.Visibility = item.IsActive ? Visibility.Visible : Visibility.Collapsed;
        FloatingTooltipBorder.Visibility = Visibility.Visible;
        FloatingTooltipBorder.Measure(new System.Windows.Size(320, 48));

        if (_reduceMotion)
        {
            PositionTooltipImmediate(item);
            FloatingTooltipBorder.Opacity = 1.0;
            FloatingTooltipScale.ScaleX = 1.0;
            FloatingTooltipScale.ScaleY = 1.0;
            return;
        }

        _tooltipOpacitySpring.Target = 1.0;
        _tooltipScaleSpring.Target = 1.0;

        if (TryComputeTooltipTargetPosition(item, out double tx, out double ty) && _tooltipOpacitySpring.Value < 0.08)
        {
            _tooltipXSpring.Snap(tx);
            _tooltipYSpring.Snap(ty + 4.0);
            _tooltipYSpring.Target = ty;
        }

        EnsureRenderLoop();
    }

    private void HideFloatingTooltip(bool snap)
    {
        if (snap)
        {
            _tooltipOpacitySpring.Snap(0.0);
            _tooltipScaleSpring.Snap(0.95);
            FloatingTooltipBorder.Opacity = 0.0;
            FloatingTooltipBorder.Visibility = Visibility.Collapsed;
            return;
        }

        _tooltipOpacitySpring.Target = 0.0;
        _tooltipScaleSpring.Target = 0.95;
        EnsureRenderLoop();
    }

    private void PositionTooltipImmediate(DockItemState item)
    {
        if (!TryComputeTooltipTargetPosition(item, out double tx, out double ty)) return;
        _tooltipXSpring.Snap(tx);
        _tooltipYSpring.Snap(ty);
        FloatingTooltipTranslate.X = tx;
        FloatingTooltipTranslate.Y = ty;
    }

    private bool TryComputeTooltipTargetPosition(DockItemState item, out double targetX, out double targetY)
    {
        targetX = 0.0;
        targetY = 0.0;
        if (!IsLoaded || DockShell.ActualWidth <= 0 || !DockShell.IsAncestorOf(item.Container))
        {
            return false;
        }

        try
        {
            Point itemCenter = item.Container.TransformToAncestor(DockShell)
                .Transform(new Point(item.Container.ActualWidth * 0.5, 0.0));
            double tooltipWidth = FloatingTooltipBorder.ActualWidth > 0
                ? FloatingTooltipBorder.ActualWidth
                : FloatingTooltipBorder.DesiredSize.Width;
            double tooltipHeight = FloatingTooltipBorder.ActualHeight > 0
                ? FloatingTooltipBorder.ActualHeight
                : FloatingTooltipBorder.DesiredSize.Height;

            double rawX = itemCenter.X + item.SpreadSpring.Value - tooltipWidth * 0.5;
            double maxX = Math.Max(4.0, DockShell.ActualWidth - tooltipWidth - 4.0);
            targetX = Math.Clamp(rawX, 4.0, maxX);

            double backdropTop = Math.Max(0.0, DockShell.ActualHeight - 48.0);
            targetY = Math.Max(0.0, backdropTop - 22.0 - tooltipHeight);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SnapAllDockItemsToRest()
    {
        foreach (var item in _dockItems)
        {
            item.ScaleSpring.Snap(1.0);
            item.LiftSpring.Snap(0.0);
            item.SpreadSpring.Snap(0.0);
            item.BounceSpring.Snap(0.0);
            item.ScaleTransform.ScaleX = 1.0;
            item.ScaleTransform.ScaleY = 1.0;
            item.TranslateTransform.X = 0.0;
            item.TranslateTransform.Y = 0.0;
        }
    }

    private void EnsureRenderLoop()
    {
        if (_isRenderLoopActive) return;
        _isRenderLoopActive = true;
        _lastRenderTimestamp = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRenderTick;
    }

    private void StopRenderLoop()
    {
        if (!_isRenderLoopActive) return;
        _isRenderLoopActive = false;
        CompositionTarget.Rendering -= OnRenderTick;
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((now - _lastRenderTimestamp) / (double)Stopwatch.Frequency, 0.001, 0.05);
        _lastRenderTimestamp = now;

        bool anyActive = false;

        // 1. Auto-hide collapse/reveal spring
        var collapseSpec = _isAutoHidden ? SpringPresets.CollapseDeparture : SpringPresets.ExpandArrival;
        double collapseY = _dockCollapseSpring.Step(dt, collapseSpec, positionTolerance: 0.2, velocityTolerance: 0.4);
        double dockAlpha = Math.Clamp(_dockOpacitySpring.Step(dt, SpringPresets.OpacityGlide, positionTolerance: 0.008, velocityTolerance: 0.02), 0.0, 1.0);

        DockTranslate.Y = collapseY;
        DockShell.Opacity = dockAlpha;

        if (!_dockCollapseSpring.IsSettled(0.2, 0.4) || !_dockOpacitySpring.IsSettled(0.008, 0.02))
        {
            anyActive = true;
        }
        else if (_isAutoHidden)
        {
            DockShell.IsHitTestVisible = false;
            SlimPeekBar.Visibility = _autoHide ? Visibility.Visible : Visibility.Collapsed;
        }

        // 2. Dock item wave magnification & neighbor separation
        int count = _dockItems.Count;
        if (count > 0 && !_reduceMotion)
        {
            if (_waveWeights.Length < count)
            {
                _waveWeights = new double[count];
                _waveCenters = new double[count];
            }

            double influenceRadius = SlotPitchDip * DockInfluenceSlots;
            for (int i = 0; i < count; i++)
            {
                double cx = (i + 0.5) * SlotPitchDip;
                _waveCenters[i] = cx;
                if (_isStripHovered)
                {
                    double u = Math.Clamp(Math.Abs(_cursorStripX - cx) / influenceRadius, 0.0, 1.0);
                    double c = Math.Cos(u * Math.PI * 0.5);
                    _waveWeights[i] = c * c;
                }
                else
                {
                    _waveWeights[i] = 0.0;
                }
            }

            for (int i = 0; i < count; i++)
            {
                double w = _waveWeights[i];
                double spread = 0.0;
                if (_isStripHovered)
                {
                    double ci = _waveCenters[i];
                    for (int j = 0; j < count; j++)
                    {
                        if (j == i || _waveWeights[j] <= 0.001) continue;
                        spread += _waveWeights[j] * DockSpreadStrength * Math.Tanh((ci - _waveCenters[j]) / 18.0);
                    }
                }

                var item = _dockItems[i];
                item.ScaleSpring.Target = 1.0 + DockMaxScaleBoost * w;
                item.LiftSpring.Target = -DockMaxLiftDip * w;
                item.SpreadSpring.Target = spread;
                item.BounceSpring.Target = 0.0;

                double s = item.ScaleSpring.Step(dt, DockWaveSpringSpec, positionTolerance: 0.002, velocityTolerance: 0.01);
                double lift = item.LiftSpring.Step(dt, DockWaveSpringSpec, positionTolerance: 0.05, velocityTolerance: 0.15);
                double spreadVal = item.SpreadSpring.Step(dt, DockWaveSpringSpec, positionTolerance: 0.05, velocityTolerance: 0.15);
                double bounceVal = item.BounceSpring.Step(dt, DockBounceSpringSpec, positionTolerance: 0.05, velocityTolerance: 0.15);

                item.ScaleTransform.ScaleX = s;
                item.ScaleTransform.ScaleY = s;
                item.TranslateTransform.X = spreadVal;
                item.TranslateTransform.Y = lift + bounceVal * 0.12;

                if (!item.ScaleSpring.IsSettled(0.002, 0.01) ||
                    !item.LiftSpring.IsSettled(0.05, 0.15) ||
                    !item.SpreadSpring.IsSettled(0.05, 0.15) ||
                    !item.BounceSpring.IsSettled(0.05, 0.15))
                {
                    anyActive = true;
                }
            }
        }

        // 3. Dynamic floating rounded tooltip pill
        if (!_reduceMotion)
        {
            if (_hoveredIndex >= 0 && _hoveredIndex < count &&
                TryComputeTooltipTargetPosition(_dockItems[_hoveredIndex], out double tx, out double ty))
            {
                _tooltipXSpring.Target = tx;
                _tooltipYSpring.Target = ty;
            }

            double tOpacity = Math.Clamp(_tooltipOpacitySpring.Step(dt, TooltipFadeSpringSpec, positionTolerance: 0.008, velocityTolerance: 0.02), 0.0, 1.0);
            double tScale = _tooltipScaleSpring.Step(dt, TooltipFadeSpringSpec, positionTolerance: 0.002, velocityTolerance: 0.01);
            double tX = _tooltipXSpring.Step(dt, TooltipPosSpringSpec, positionTolerance: 0.1, velocityTolerance: 0.25);
            double tY = _tooltipYSpring.Step(dt, TooltipPosSpringSpec, positionTolerance: 0.1, velocityTolerance: 0.25);

            FloatingTooltipBorder.Opacity = tOpacity;
            FloatingTooltipScale.ScaleX = tScale;
            FloatingTooltipScale.ScaleY = tScale;
            FloatingTooltipTranslate.X = tX;
            FloatingTooltipTranslate.Y = tY + (1.0 - tOpacity) * 4.0;

            if (_tooltipOpacitySpring.Target <= 0.0 && _tooltipOpacitySpring.IsSettled(0.008, 0.02))
            {
                FloatingTooltipBorder.Visibility = Visibility.Collapsed;
            }

            if (!_tooltipOpacitySpring.IsSettled(0.008, 0.02) ||
                !_tooltipScaleSpring.IsSettled(0.002, 0.01) ||
                !_tooltipXSpring.IsSettled(0.1, 0.25) ||
                !_tooltipYSpring.IsSettled(0.1, 0.25))
            {
                anyActive = true;
            }
        }

        if (!anyActive && !_isStripHovered)
        {
            StopRenderLoop();
        }
    }

    private void SetDockCollapsed(bool collapsed, bool snap = false)
    {
        _isAutoHidden = collapsed;
        double targetY = collapsed ? AutoHideCollapsedOffsetY : 0.0;
        double targetOpacity = collapsed ? 0.0 : 1.0;

        PeekHotzone.Visibility = _autoHide ? Visibility.Visible : Visibility.Collapsed;

        if (!collapsed)
        {
            DockShell.IsHitTestVisible = true;
            SlimPeekBar.Visibility = Visibility.Collapsed;
        }
        else
        {
            _isStripHovered = false;
            _hoveredIndex = -1;
            HideFloatingTooltip(snap: true);
        }

        if (snap || _reduceMotion)
        {
            _dockCollapseSpring.Snap(targetY);
            _dockOpacitySpring.Snap(targetOpacity);
            DockTranslate.Y = targetY;
            DockShell.Opacity = targetOpacity;
            DockShell.IsHitTestVisible = !collapsed;
            SlimPeekBar.Visibility = (_autoHide && collapsed) ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        _dockCollapseSpring.Target = targetY;
        _dockOpacitySpring.Target = targetOpacity;
        EnsureRenderLoop();
    }

    private bool IsPointerInsideDock() =>
        DockShell.IsMouseOver || PeekHotzone.IsMouseOver;

    private void RefreshReduceMotionPreference()
    {
        bool osReduced = !SystemParameters.ClientAreaAnimation;
        bool appReduced = false;

        try
        {
            string settingsPath = SettingsStore.SettingsPath;
            if (File.Exists(settingsPath))
            {
                string json = File.ReadAllText(settingsPath);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("ReduceMotion", out var prop) &&
                    (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
                {
                    appReduced = prop.GetBoolean();
                }
            }
        }
        catch
        {
            // Ignore settings read errors; keep current flag.
        }

        ReduceMotion = osReduced || appReduced;
    }

    private static bool HwndSequenceMatches(
        List<DockItemState> existing,
        IReadOnlyList<(IntPtr Hwnd, string Title)> incoming)
    {
        if (existing.Count != incoming.Count) return false;
        for (int i = 0; i < existing.Count; i++)
        {
            if (existing[i].Hwnd != incoming[i].Hwnd)
            {
                return false;
            }
        }
        return true;
    }

    private static string NormalizeTitle(string? rawTitle) =>
        string.IsNullOrWhiteSpace(rawTitle) ? "Window" : rawTitle.Trim();

    private void DockInteractive_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_autoHide) return;
        _autoHideTimer.Stop();
        if (_isAutoHidden)
        {
            SetDockCollapsed(false);
        }
    }

    private void DockInteractive_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_autoHide || _isContextMenuOpen) return;
        if (IsPointerInsideDock()) return;
        _autoHideTimer.Stop();
        _autoHideTimer.Start();
    }

    private void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        OpenStartMenu();
        StartClicked?.Invoke(this, EventArgs.Empty);
    }

    private void MediaPillBtn_Click(object sender, RoutedEventArgs e) =>
        MediaClicked?.Invoke(this, EventArgs.Empty);

    private void FocusBadgeBtn_Click(object sender, RoutedEventArgs e) =>
        FocusTimerClicked?.Invoke(this, EventArgs.Empty);

    private void SettingsBtn_Click(object sender, RoutedEventArgs e) =>
        SettingsClicked?.Invoke(this, EventArgs.Empty);
}
