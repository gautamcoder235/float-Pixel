using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FloatPixel.Core.Localization;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Cursors = System.Windows.Input.Cursors;
using MenuItem = System.Windows.Controls.MenuItem;
using Orientation = System.Windows.Controls.Orientation;

namespace FloatPixel.Views;

/// <summary>
/// Docked notch-styled taskbar replacement positioned at the bottom edge of <see cref="SystemParameters.WorkArea"/>.
/// Uses <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE</c> with Topmost and optional AutoHide behavior.
/// </summary>
public partial class CustomTaskbarWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const byte VK_LWIN = 0x5B;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly List<(IntPtr Hwnd, string Title)> _currentWindows = new();

    private IntPtr _hwnd;
    private IntPtr _activeHwnd;
    private bool _autoHide;
    private bool _isAutoHidden;
    private bool _isContextMenuOpen;
    private bool _showTray = true;
    private string _timeFormat = "system";
    private string _closeLabel = "Close";
    private string _switchLabel = "Switch";
    private Rect? _targetBoundsDip;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    /// <summary>Raised when the user clicks the Start button.</summary>
    public event EventHandler? StartClicked;

    /// <summary>Raised when the user clicks an open window pill to focus/restore it.</summary>
    public event EventHandler<IntPtr>? WindowClicked;

    /// <summary>Raised when the user requests closing an open window from its pill.</summary>
    public event EventHandler<IntPtr>? WindowCloseRequested;

    /// <summary>Raised when the user clicks the Now Playing mini pill.</summary>
    public event EventHandler? MediaClicked;

    /// <summary>Raised when the user clicks the Focus Timer badge.</summary>
    public event EventHandler? FocusTimerClicked;

    /// <summary>Raised when the user clicks the Settings gear button.</summary>
    public event EventHandler? SettingsClicked;

    /// <summary>Gets whether auto-hide behavior is currently enabled.</summary>
    public bool AutoHideEnabled => _autoHide;

    public CustomTaskbarWindow()
    {
        InitializeComponent();

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock(DateTime.Now, _timeFormat);
        _clockTimer.Start();

        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            if (_autoHide && !RootHost.IsMouseOver && !_isContextMenuOpen)
            {
                SetDockCollapsed(true);
            }
        };

        SizeChanged += (_, _) => Reposition();
        Loaded += (_, _) =>
        {
            UpdateClock(DateTime.Now, _timeFormat);
            Reposition();
            if (_autoHide && !RootHost.IsMouseOver)
            {
                SetDockCollapsed(true);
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
        _clockTimer.Stop();
        _autoHideTimer.Stop();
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
        _timeFormat = string.IsNullOrWhiteSpace(timeFormat) ? "system" : timeFormat;

        var bgKey = glassSurface ? "IslandGlassBrush" : "IslandSurfaceBrush";
        if (TryFindResource(bgKey) is Brush surfaceBrush)
        {
            DockShell.Background = surfaceBrush;
        }

        TrayCluster.Visibility = _showTray ? Visibility.Visible : Visibility.Collapsed;
        UpdateClock(DateTime.Now, _timeFormat);

        if (!_autoHide)
        {
            _autoHideTimer.Stop();
            SetDockCollapsed(false);
        }
        else if (!RootHost.IsMouseOver && !_isContextMenuOpen)
        {
            SetDockCollapsed(true);
        }

        Reposition();
    }

    /// <summary>Toggles only the AutoHide option.</summary>
    public void SetAutoHide(bool autoHide)
    {
        Configure(autoHide, _showTray, false, _timeFormat);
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
        StartLabelText.Text = loc.T("Start");
        StartBtn.ToolTip = loc.T("Start");
        SettingsBtn.ToolTip = loc.T("Settings");
        FocusBadgeBtn.ToolTip = loc.T("Focus timer");
        NoWindowsText.Text = loc.T("No open windows");
        _closeLabel = loc.T("Close");
        _switchLabel = loc.T("Switch");

        if (MediaMiniTitle.Tag is not string activeTitle || string.IsNullOrWhiteSpace(activeTitle))
        {
            MediaMiniTitle.Text = loc.T("Nothing playing");
        }
        UpdateClock(DateTime.Now, _timeFormat);
    }

    /// <summary>
    /// Updates the live open windows strip from an enumerated list of <c>(Hwnd, Title)</c> pairs.
    /// </summary>
    public void UpdateWindows(IReadOnlyList<(IntPtr Hwnd, string Title)> windows, IntPtr activeHwnd = default)
    {
        ArgumentNullException.ThrowIfNull(windows);

        if (_activeHwnd == activeHwnd && SequenceMatches(_currentWindows, windows))
        {
            return;
        }

        _activeHwnd = activeHwnd;
        _currentWindows.Clear();
        _currentWindows.AddRange(windows);

        WindowsStripPanel.Children.Clear();
        NoWindowsText.Visibility = windows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var (hwnd, rawTitle) in windows)
        {
            string title = string.IsNullOrWhiteSpace(rawTitle) ? "Window" : rawTitle.Trim();
            bool isActive = activeHwnd != IntPtr.Zero && hwnd == activeHwnd;

            var pill = BuildWindowPill(hwnd, title, isActive);
            WindowsStripPanel.Children.Add(pill);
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
    public void UpdateClock(DateTime now, string? timeFormat = null, CultureInfo? culture = null)
    {
        var ci = culture ?? CultureInfo.CurrentCulture;
        string fmt = string.IsNullOrWhiteSpace(timeFormat) ? _timeFormat : timeFormat;

        ClockTimeText.Text = fmt.ToLowerInvariant() switch
        {
            "12h" => now.ToString("h:mm tt", ci),
            "24h" => now.ToString("HH:mm", ci),
            _ => now.ToString(ci.DateTimeFormat.ShortTimePattern, ci)
        };
        ClockDateText.Text = now.ToString("ddd, MMM d", ci);
    }

    /// <summary>
    /// Docks the bar centered along the bottom edge of the target WorkArea.
    /// </summary>
    public void Reposition()
    {
        var area = _targetBoundsDip ?? SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double height = ActualHeight > 0 ? ActualHeight : 50;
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

    private Border BuildWindowPill(IntPtr hwnd, string title, bool isActive)
    {
        var bgKey = isActive ? "TileActiveBlueBrush" : "TileSurfaceBrush";
        var borderKey = isActive ? "AgentCardBorderBrush" : "SurfaceSubtleBorderBrush";
        var fgKey = isActive ? "TextPrimaryBrush" : "TextSecondaryBrush";

        var pillBorder = new Border
        {
            Background = TryFindResource(bgKey) as Brush,
            BorderBrush = TryFindResource(borderKey) as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusTab"),
            Padding = new Thickness(8, 3, 6, 3),
            Margin = new Thickness(0, 0, 5, 0),
            Cursor = Cursors.Hand,
            ToolTip = title,
            Tag = hwnd
        };

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var titleText = new TextBlock
        {
            Text = title,
            Foreground = TryFindResource(fgKey) as Brush,
            FontFamily = TryFindResource("ActiveUiFont") as System.Windows.Media.FontFamily,
            FontSize = (double)FindResource("FontSizeXs"),
            FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
            MaxWidth = 136,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(titleText);

        var closePath = new System.Windows.Shapes.Path
        {
            Width = 8,
            Height = 8,
            Stretch = Stretch.Uniform,
            Stroke = TryFindResource("TextMutedBrush") as Brush,
            StrokeThickness = 1.8,
            Data = TryFindResource("Lucide_X") as Geometry
        };
        var closeBtn = new Button
        {
            Content = closePath,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 2, 2),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = Cursors.Hand,
            ToolTip = _closeLabel,
            VerticalAlignment = VerticalAlignment.Center
        };
        closeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            WindowCloseRequested?.Invoke(this, hwnd);
        };
        row.Children.Add(closeBtn);

        Grid.SetRow(row, 0);
        layout.Children.Add(row);

        if (isActive)
        {
            var indicator = new Border
            {
                Width = 14,
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Background = TryFindResource("ActiveAccentBrush") as Brush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            Grid.SetRow(indicator, 1);
            layout.Children.Add(indicator);
        }

        pillBorder.Child = layout;

        pillBorder.MouseEnter += (_, _) =>
        {
            if (!isActive && TryFindResource("TileHoverBrush") is Brush hoverBrush)
            {
                pillBorder.Background = hoverBrush;
            }
        };
        pillBorder.MouseLeave += (_, _) =>
        {
            if (TryFindResource(bgKey) is Brush normalBrush)
            {
                pillBorder.Background = normalBrush;
            }
        };
        pillBorder.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            WindowClicked?.Invoke(this, hwnd);
        };
        pillBorder.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                WindowCloseRequested?.Invoke(this, hwnd);
            }
        };

        var menu = new ContextMenu();
        var switchItem = new MenuItem { Header = _switchLabel };
        switchItem.Click += (_, _) => WindowClicked?.Invoke(this, hwnd);
        var closeItem = new MenuItem { Header = _closeLabel };
        closeItem.Click += (_, _) => WindowCloseRequested?.Invoke(this, hwnd);
        menu.Items.Add(switchItem);
        menu.Items.Add(closeItem);
        pillBorder.ContextMenu = menu;
        pillBorder.ContextMenuOpening += (_, _) => _isContextMenuOpen = true;
        pillBorder.ContextMenuClosing += (_, _) =>
        {
            _isContextMenuOpen = false;
            if (_autoHide && !RootHost.IsMouseOver)
            {
                _autoHideTimer.Stop();
                _autoHideTimer.Start();
            }
        };

        return pillBorder;
    }

    private static bool SequenceMatches(
        List<(IntPtr Hwnd, string Title)> existing,
        IReadOnlyList<(IntPtr Hwnd, string Title)> incoming)
    {
        if (existing.Count != incoming.Count) return false;
        for (int i = 0; i < existing.Count; i++)
        {
            if (existing[i].Hwnd != incoming[i].Hwnd ||
                !string.Equals(existing[i].Title, incoming[i].Title, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private void SetDockCollapsed(bool collapsed)
    {
        _isAutoHidden = collapsed;
        double targetY = collapsed ? 48.0 : 0.0;
        double targetOpacity = collapsed ? 0.0 : 1.0;

        DockShell.IsHitTestVisible = !collapsed;
        PeekHotzone.Visibility = _autoHide ? Visibility.Visible : Visibility.Collapsed;
        SlimPeekBar.Visibility = (_autoHide && collapsed) ? Visibility.Visible : Visibility.Collapsed;

        var ease = new ExponentialEase { Exponent = 4.5, EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(240);

        DockTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, duration) { EasingFunction = ease });
        DockShell.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    private void RootHost_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_autoHide) return;
        _autoHideTimer.Stop();
        if (_isAutoHidden)
        {
            SetDockCollapsed(false);
        }
    }

    private void RootHost_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_autoHide || _isContextMenuOpen) return;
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
