using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Orientation = System.Windows.Controls.Orientation;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class ControlsPanelView : UserControl
{
    private static readonly Geometry CheckGeometry = Geometry.Parse("M20,6 L9,17 L4,12");

    private SystemControlSnapshot? _lastSnapshot;
    private LocalizationService? _lastLoc;
    private IReadOnlyList<(string Id, string Name, bool IsActive)>? _customPowerPlans;
    private Action? _overlaySettingsAction;
    private bool _isDraggingBrightness;
    private bool _isDraggingVolume;
    private DateTimeOffset _lastBrightnessInteractUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastVolumeInteractUtc = DateTimeOffset.MinValue;
    private double _targetBrightnessNorm = 1.0;
    private double _currentBrightnessNorm = 1.0;
    private double _targetVolumeNorm = 0.75;
    private double _currentVolumeNorm = 0.75;
    private int _lastSentBrightness = -1;
    private int _lastSentVolume = -1;
    private bool _isSliderLoopActive;
    private long _lastSliderTicks;
    private bool _isOverlayOpen;

    public event EventHandler<int>? BrightnessChanged;
    public event EventHandler<int>? VolumeChanged;
    public event EventHandler? WifiClicked;
    public event EventHandler? BluetoothClicked;
    public event EventHandler? NightLightClicked;
    public event EventHandler? FocusClicked;
    public event EventHandler? MuteClicked;
    public event EventHandler? SoundClicked;
    public event EventHandler<PowerModeKind>? PowerModeClicked;
    public event EventHandler<string>? OutputDeviceSelected;
    public event EventHandler<string>? PowerPlanSelected;
    public event EventHandler<string>? OpenWindowsSettingsRequested;

    public ControlsPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var targets = CollectEntranceTargets();
        if (e.NewValue is true)
        {
            SmoothReveal.StaggerElements(
                targets,
                stepMs: 16,
                maxTotalStaggerMs: 125,
                durationMs: 210,
                offsetY: 9.0,
                startScale: 0.96);
        }
        else
        {
            foreach (var target in targets)
            {
                SmoothReveal.SnapVisible(target);
            }
            if (!_isOverlayOpen && ControlListOverlay.Visibility == Visibility.Visible)
            {
                SmoothReveal.SnapVisible(ControlListOverlay);
                ControlListOverlay.Visibility = Visibility.Collapsed;
            }
        }
    }

    private List<UIElement> CollectEntranceTargets()
    {
        var targets = new List<UIElement>(10)
        {
            BrightnessTrack,
            VolumeTrack
        };

        if (Content is Grid root && root.Children.Count > 0 && root.Children[0] is Grid topGrid)
        {
            foreach (UIElement child in topGrid.Children)
            {
                if (child is UniformGrid ug)
                {
                    foreach (UIElement tile in ug.Children)
                    {
                        targets.Add(tile);
                    }
                }
            }
            if (root.Children.Count > 1)
            {
                targets.Add(root.Children[1]); // Bottom Power Mode bar
            }
        }
        return targets;
    }

    public void ApplySnapshot(SystemControlSnapshot c, bool focusActive, LocalizationService loc)
    {
        _lastSnapshot = c;
        _lastLoc = loc;

        TileWifiTitle.Text = loc.T("Wi-Fi");
        TileBluetoothTitle.Text = loc.T("Bluetooth");
        TileNightLightTitle.Text = loc.T("Night light");
        TileNightLightSub.Text = loc.T("Settings");
        TileFocusTitle.Text = loc.T("Focus");
        TileMuteTitle.Text = loc.T("Mute");
        TileSoundTitle.Text = loc.T("Sound");
        PowerPlanBtn.ToolTip = loc.T("Power plan");

        PowerBatteryBtn.Content = loc.T("Battery saver");
        PowerBalancedBtn.Content = loc.T("Balanced");
        PowerPerfBtn.Content = loc.T("Performance");

        if (!_isDraggingVolume && (DateTimeOffset.UtcNow - _lastVolumeInteractUtc).TotalMilliseconds > 650)
        {
            VolumePctText.Text = $"{c.VolumePercent}%";
            SetSliderTarget(isBrightness: false, c.VolumePercent / 100.0);
        }

        if (!_isDraggingBrightness && (DateTimeOffset.UtcNow - _lastBrightnessInteractUtc).TotalMilliseconds > 650)
        {
            BrightnessPctText.Text = $"{c.BrightnessPercent}%";
            SetSliderTarget(isBrightness: true, c.BrightnessPercent / 100.0);
        }

        ApplyControlTileState(
            TileWifi, TileWifiIcon, TileWifiTitle, TileWifiSub,
            isActive: c.WifiOn,
            subtitle: loc.T(c.WifiOn ? "On" : "Off"),
            TileWifiChevron);

        ApplyControlTileState(
            TileBluetooth, TileBluetoothIcon, TileBluetoothTitle, TileBluetoothSub,
            isActive: c.BluetoothOn,
            subtitle: c.BluetoothAvailable ? loc.T(c.BluetoothOn ? "On" : "Off") : loc.T("n/a"),
            TileBluetoothChevron);

        ApplyControlTileState(
            TileNightLight, TileNightLightIcon, TileNightLightTitle, TileNightLightSub,
            isActive: false,
            subtitle: loc.T("Settings"),
            TileNightLightChevron);

        ApplyControlTileState(
            TileFocus, TileFocusIcon, TileFocusTitle, TileFocusSub,
            isActive: focusActive,
            subtitle: focusActive ? loc.T("focus") : loc.T("Off"));

        ApplyControlTileState(
            TileMute, TileMuteIcon, TileMuteTitle, TileMuteSub,
            isActive: c.IsMuted,
            subtitle: c.IsMuted ? loc.T("Muted") : loc.T("Sound on"));

        ApplyControlTileState(
            TileSound, TileSoundIcon, TileSoundTitle, TileSoundSub,
            isActive: false,
            subtitle: c.DefaultSpeakerName,
            TileSoundChevron);

        SetPowerPill(PowerBatteryBtn, c.PowerMode == PowerModeKind.Battery);
        SetPowerPill(PowerBalancedBtn, c.PowerMode == PowerModeKind.Balanced);
        SetPowerPill(PowerPerfBtn, c.PowerMode == PowerModeKind.Performance);
    }

    private static readonly SolidColorBrush ActiveTileIconBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush ActiveTileSubBrush = CreateFrozenBrush(0xE0, 0xEE, 0xFF);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static void ApplyControlTileState(
        System.Windows.Controls.Button tile,
        System.Windows.Shapes.Path icon,
        TextBlock title,
        TextBlock sub,
        bool isActive,
        string subtitle,
        System.Windows.Shapes.Path? chevron = null)
    {
        tile.Tag = isActive ? "Active" : null;
        sub.Text = subtitle;

        if (isActive)
        {
            icon.Stroke = ActiveTileIconBrush;
            title.Foreground = ActiveTileIconBrush;
            sub.Foreground = ActiveTileSubBrush;
            if (chevron is not null) chevron.Stroke = ActiveTileSubBrush;
        }
        else
        {
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextSecondaryBrush");
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSubtleBrush");
            chevron?.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMutedBrush");
        }
    }

    public void SetPowerPlans(IReadOnlyList<(string Id, string Name, bool IsActive)> plans)
    {
        _customPowerPlans = plans;
    }

    public void ShowOutputDevicesOverlay(IReadOnlyList<AudioDeviceInfo> devices, LocalizationService loc)
    {
        var rows = devices
            .Select(d => (d.Id, d.Name, d.IsDefault))
            .ToList();

        ShowQuickOverlay(
            loc.T("Switch audio output"),
            rows,
            id => OutputDeviceSelected?.Invoke(this, id),
            loc.T("Windows settings"),
            () =>
            {
                SoundClicked?.Invoke(this, EventArgs.Empty);
                OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:sound");
            },
            loc.T("No devices found."));
    }

    public void ShowPowerPlansOverlay(IReadOnlyList<(string Id, string Name, bool IsActive)> plans, LocalizationService loc)
    {
        ShowQuickOverlay(
            loc.T("Power plan"),
            plans,
            id => PowerPlanSelected?.Invoke(this, id),
            loc.T("Windows settings"),
            () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:powersleep"),
            loc.T("Power mode unavailable"));
    }

    public void DismissOverlay()
    {
        _isOverlayOpen = false;
        _overlaySettingsAction = null;
        SmoothReveal.HideAnimated(ControlListOverlay, durationMs: 165, offsetY: 8.0, endScale: 0.96);
    }

    private void ShowWifiOverlay()
    {
        var loc = _lastLoc;
        bool wifiOn = _lastSnapshot?.WifiOn ?? false;
        var items = new List<(string Id, string Label, bool IsActive)>
        {
            ("toggle", wifiOn ? (loc?.T("Turn off") ?? "Turn off") : (loc?.T("Turn on Wi-Fi") ?? "Turn on Wi-Fi"), wifiOn)
        };
        ShowQuickOverlay(
            loc?.T("Wi-Fi") ?? "Wi-Fi",
            items,
            _ => WifiClicked?.Invoke(this, EventArgs.Empty),
            loc?.T("Windows settings") ?? "Windows settings",
            () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:network-wifi"));
    }

    private void ShowBluetoothOverlay()
    {
        var loc = _lastLoc;
        bool btOn = _lastSnapshot?.BluetoothOn ?? false;
        var items = new List<(string Id, string Label, bool IsActive)>
        {
            ("toggle", btOn ? (loc?.T("Turn off") ?? "Turn off") : (loc?.T("Turn on Bluetooth") ?? "Turn on Bluetooth"), btOn)
        };
        ShowQuickOverlay(
            loc?.T("Bluetooth") ?? "Bluetooth",
            items,
            _ => BluetoothClicked?.Invoke(this, EventArgs.Empty),
            loc?.T("Windows settings") ?? "Windows settings",
            () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:bluetooth"));
    }

    private void ShowDefaultPowerOverlay()
    {
        var loc = _lastLoc;
        if (_customPowerPlans is { Count: > 0 } && loc is not null)
        {
            ShowPowerPlansOverlay(_customPowerPlans, loc);
            return;
        }

        var current = _lastSnapshot?.PowerMode ?? PowerModeKind.Balanced;
        var items = new List<(string Id, string Label, bool IsActive)>
        {
            ("Battery", loc?.T("Battery saver") ?? "Battery saver", current == PowerModeKind.Battery),
            ("Balanced", loc?.T("Balanced") ?? "Balanced", current == PowerModeKind.Balanced),
            ("Performance", loc?.T("Performance") ?? "Performance", current == PowerModeKind.Performance)
        };
        ShowQuickOverlay(
            loc?.T("Power plan") ?? "Power plan",
            items,
            id =>
            {
                if (Enum.TryParse<PowerModeKind>(id, out var mode))
                {
                    PowerModeClicked?.Invoke(this, mode);
                }
                else
                {
                    PowerPlanSelected?.Invoke(this, id);
                }
            },
            loc?.T("Windows settings") ?? "Windows settings",
            () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:powersleep"));
    }

    private void ShowQuickOverlay(
        string title,
        IReadOnlyList<(string Id, string Label, bool IsActive)> items,
        Action<string> onSelected,
        string? settingsLabel = null,
        Action? onSettingsClicked = null,
        string? emptyMessage = null)
    {
        OverlayTitleText.Text = title;
        OverlayItemsPanel.Children.Clear();

        var tileStyle = (Style)System.Windows.Application.Current.FindResource("TileBtnStyle");
        var activeTileBrush = (Brush)System.Windows.Application.Current.FindResource("TileActiveBlueBrush");
        var accentBrush = (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");
        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");

        if (items.Count == 0)
        {
            OverlayItemsPanel.Children.Add(new TextBlock
            {
                Text = emptyMessage ?? "No items",
                Foreground = subtleBrush,
                FontSize = 12,
                Margin = new Thickness(2, 16, 2, 0)
            });
        }
        else
        {
            foreach (var item in items)
            {
                var btn = new System.Windows.Controls.Button
                {
                    Style = tileStyle,
                    Tag = item.IsActive ? "Active" : null,
                    HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = item.Label,
                    Foreground = item.IsActive ? primaryBrush : secondaryBrush,
                    FontSize = 12,
                    FontWeight = item.IsActive ? FontWeights.SemiBold : FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(text);

                if (item.IsActive)
                {
                    var check = new System.Windows.Shapes.Path
                    {
                        Width = 12,
                        Height = 12,
                        Stretch = Stretch.Uniform,
                        Stroke = accentBrush,
                        StrokeThickness = 2.2,
                        Data = CheckGeometry,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 0, 0)
                    };
                    Grid.SetColumn(check, 1);
                    row.Children.Add(check);
                }

                btn.Content = row;
                var capturedId = item.Id;
                btn.Click += (_, _) =>
                {
                    DismissOverlay();
                    onSelected(capturedId);
                };
                OverlayItemsPanel.Children.Add(btn);
            }
        }

        _overlaySettingsAction = onSettingsClicked;
        if (!string.IsNullOrWhiteSpace(settingsLabel) && onSettingsClicked is not null)
        {
            OverlaySettingsBtn.Content = settingsLabel;
            OverlaySettingsBtn.Visibility = Visibility.Visible;
        }
        else
        {
            OverlaySettingsBtn.Visibility = Visibility.Collapsed;
        }

        _isOverlayOpen = true;
        SmoothReveal.ShowAnimated(ControlListOverlay, durationMs: 210, offsetY: 10.0, startScale: 0.95);
        SmoothReveal.StaggerChildren(
            OverlayItemsPanel,
            stepMs: 18,
            maxTotalStaggerMs: 100,
            durationMs: 200,
            offsetY: 8.0,
            startScale: 0.97);
    }

    private static void SetPowerPill(System.Windows.Controls.Button btn, bool active)
    {
        var activeBg = (Brush)System.Windows.Application.Current.FindResource("WhitePillBgBrush");
        var inverseFg = (Brush)System.Windows.Application.Current.FindResource("TextInverseBrush");
        var mutedFg = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        btn.Background = active ? activeBg : Brushes.Transparent;
        btn.Foreground = active ? inverseFg : mutedFg;
    }

    private void BrightnessTrack_Mouse(object sender, MouseButtonEventArgs e)
    {
        _isDraggingBrightness = true;
        BrightnessTrack.CaptureMouse();
        ApplyVerticalPill(BrightnessTrack, e, pct =>
        {
            _lastBrightnessInteractUtc = DateTimeOffset.UtcNow;
            SetSliderTarget(isBrightness: true, pct / 100.0);
            if (_lastSentBrightness != pct)
            {
                _lastSentBrightness = pct;
                BrightnessChanged?.Invoke(this, pct);
            }
        }, BrightnessPctText);
    }

    private void BrightnessTrack_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingBrightness || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyVerticalPill(BrightnessTrack, e, pct =>
        {
            _lastBrightnessInteractUtc = DateTimeOffset.UtcNow;
            SetSliderTarget(isBrightness: true, pct / 100.0);
            if (_lastSentBrightness != pct)
            {
                _lastSentBrightness = pct;
                BrightnessChanged?.Invoke(this, pct);
            }
        }, BrightnessPctText);
    }

    private void BrightnessTrack_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingBrightness = false;
        if (BrightnessTrack.IsMouseCaptured) BrightnessTrack.ReleaseMouseCapture();
    }

    private void BrightnessTrack_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        int cur = _lastSentBrightness >= 0 ? _lastSentBrightness : (int)Math.Round(_targetBrightnessNorm * 100.0);
        int next = Math.Clamp(cur + (e.Delta > 0 ? 5 : -5), 0, 100);
        _lastBrightnessInteractUtc = DateTimeOffset.UtcNow;
        _lastSentBrightness = next;
        BrightnessPctText.Text = $"{next}%";
        SetSliderTarget(isBrightness: true, next / 100.0);
        BrightnessChanged?.Invoke(this, next);
        e.Handled = true;
    }

    private void VolumeTrack_Mouse(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVolume = true;
        VolumeTrack.CaptureMouse();
        ApplyVerticalPill(VolumeTrack, e, pct =>
        {
            _lastVolumeInteractUtc = DateTimeOffset.UtcNow;
            SetSliderTarget(isBrightness: false, pct / 100.0);
            if (_lastSentVolume != pct)
            {
                _lastSentVolume = pct;
                VolumeChanged?.Invoke(this, pct);
            }
        }, VolumePctText);
    }

    private void VolumeTrack_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingVolume || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyVerticalPill(VolumeTrack, e, pct =>
        {
            _lastVolumeInteractUtc = DateTimeOffset.UtcNow;
            SetSliderTarget(isBrightness: false, pct / 100.0);
            if (_lastSentVolume != pct)
            {
                _lastSentVolume = pct;
                VolumeChanged?.Invoke(this, pct);
            }
        }, VolumePctText);
    }

    private void VolumeTrack_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVolume = false;
        if (VolumeTrack.IsMouseCaptured) VolumeTrack.ReleaseMouseCapture();
    }

    private void VolumeTrack_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        int cur = _lastSentVolume >= 0 ? _lastSentVolume : (int)Math.Round(_targetVolumeNorm * 100.0);
        int next = Math.Clamp(cur + (e.Delta > 0 ? 4 : -4), 0, 100);
        _lastVolumeInteractUtc = DateTimeOffset.UtcNow;
        _lastSentVolume = next;
        VolumePctText.Text = $"{next}%";
        SetSliderTarget(isBrightness: false, next / 100.0);
        VolumeChanged?.Invoke(this, next);
        e.Handled = true;
    }

    private void Track_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isDraggingBrightness = false;
        _isDraggingVolume = false;
    }

    private void SetSliderTarget(bool isBrightness, double norm)
    {
        norm = Math.Clamp(norm, 0.025, 1.0);
        if (isBrightness) _targetBrightnessNorm = norm;
        else _targetVolumeNorm = norm;

        if (!_isSliderLoopActive)
        {
            _isSliderLoopActive = true;
            _lastSliderTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnSliderRenderFrame;
        }
    }

    private void OnSliderRenderFrame(object? sender, EventArgs e)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = _lastSliderTicks == 0 ? 1.0 / 60.0 : (double)(now - _lastSliderTicks) / System.Diagnostics.Stopwatch.Frequency;
        _lastSliderTicks = now;
        dt = Math.Clamp(dt, 0.001, 0.05);

        double k = 1.0 - Math.Exp(-24.0 * dt);
        _currentBrightnessNorm += (_targetBrightnessNorm - _currentBrightnessNorm) * k;
        _currentVolumeNorm += (_targetVolumeNorm - _currentVolumeNorm) * k;

        BrightnessFillScale.ScaleY = Math.Clamp(_currentBrightnessNorm, 0.025, 1.0);
        VolumeFillScale.ScaleY = Math.Clamp(_currentVolumeNorm, 0.025, 1.0);

        if (Math.Abs(_targetBrightnessNorm - _currentBrightnessNorm) < 0.002 &&
            Math.Abs(_targetVolumeNorm - _currentVolumeNorm) < 0.002)
        {
            BrightnessFillScale.ScaleY = _targetBrightnessNorm;
            VolumeFillScale.ScaleY = _targetVolumeNorm;
            _currentBrightnessNorm = _targetBrightnessNorm;
            _currentVolumeNorm = _targetVolumeNorm;
            _isSliderLoopActive = false;
            CompositionTarget.Rendering -= OnSliderRenderFrame;
        }
    }

    private static void ApplyVerticalPill(Border track, System.Windows.Input.MouseEventArgs e, Action<int> apply, TextBlock label)
    {
        double height = Math.Max(1.0, track.ActualHeight);
        var pos = e.GetPosition(track);
        int pct = (int)Math.Clamp(Math.Round((1.0 - pos.Y / height) * 100.0), 0, 100);
        label.Text = $"{pct}%";
        apply(pct);
    }

    private void TileWifi_Click(object sender, RoutedEventArgs e) => WifiClicked?.Invoke(this, EventArgs.Empty);
    private void TileBluetooth_Click(object sender, RoutedEventArgs e) => BluetoothClicked?.Invoke(this, EventArgs.Empty);
    private void TileNightLight_Click(object sender, RoutedEventArgs e) => NightLightClicked?.Invoke(this, EventArgs.Empty);
    private void TileFocus_Click(object sender, RoutedEventArgs e) => FocusClicked?.Invoke(this, EventArgs.Empty);
    private void TileMute_Click(object sender, RoutedEventArgs e) => MuteClicked?.Invoke(this, EventArgs.Empty);

    private void TileSound_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSnapshot is { OutputDevices.Count: > 0 } && _lastLoc is not null)
        {
            ShowOutputDevicesOverlay(_lastSnapshot.OutputDevices, _lastLoc);
        }
        else
        {
            SoundClicked?.Invoke(this, EventArgs.Empty);
        }
    }

    private void WifiChevronBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ShowWifiOverlay();
    }

    private void BluetoothChevronBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ShowBluetoothOverlay();
    }

    private void TileWifi_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowWifiOverlay();
    }

    private void TileBluetooth_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowBluetoothOverlay();
    }

    private void PowerPlanBtn_Click(object sender, RoutedEventArgs e) => ShowDefaultPowerOverlay();

    private void PowerBar_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowDefaultPowerOverlay();
    }

    private void OverlayCloseBtn_Click(object sender, RoutedEventArgs e) => DismissOverlay();

    private void OverlaySettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        var action = _overlaySettingsAction;
        DismissOverlay();
        action?.Invoke();
    }

    private void PowerMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag)
        {
            PowerModeClicked?.Invoke(this, Enum.Parse<PowerModeKind>(tag));
        }
    }
}
