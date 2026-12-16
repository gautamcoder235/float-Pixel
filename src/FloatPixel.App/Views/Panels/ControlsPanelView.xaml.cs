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
    private enum OverlayKind { None, Wifi, Bluetooth, NightLight, Sound, Power }

    private static readonly Geometry CheckGeometry = Geometry.Parse("M20,6 L9,17 L4,12");
    private static readonly Geometry MoonGeometry = Geometry.Parse("M12,3 A6,6 0 0,0 21,12 A9,9 0 1,1 12,3 Z");
    private static readonly Geometry WifiGeometry = Geometry.Parse("M12,20 H12.01 M8.5,16.429 A5,5 0 0,1 15.5,16.429 M5,12.859 A10,10 0 0,1 19,12.859 M2,8.82 A15,15 0 0,1 22,8.82");
    private static readonly Geometry LockGeometry = Geometry.Parse("M7,11 V7 A5,5 0 0,1 17,7 V11 M5,11 H19 A2,2 0 0,1 21,13 V20 A2,2 0 0,1 19,22 H5 A2,2 0 0,1 3,20 V13 A2,2 0 0,1 5,11 Z");
    private static readonly Geometry HeadphonesGeometry = Geometry.Parse("M3,18 V12 A9,9 0 0,1 21,12 V18 M21,19 A2,2 0 0,1 19,21 H18 A2,2 0 0,1 16,19 V16 A2,2 0 0,1 18,14 H21 Z M3,19 A2,2 0 0,0 5,21 H6 A2,2 0 0,0 8,19 V16 A2,2 0 0,0 6,14 H3 Z");
    private static readonly Geometry BluetoothGeometry = Geometry.Parse("M7,7 L17,17 L12,22 V2 L17,7 L7,17");

    private SystemControlSnapshot? _lastSnapshot;
    private LocalizationService? _lastLoc;
    private IReadOnlyList<(string Id, string Name, bool IsActive)>? _customPowerPlans;
    private Action? _overlaySettingsAction;
    private Action? _overlayRefreshAction;
    private Action? _overlayToggleAction;
    private OverlayKind _activeOverlayKind;
    private string? _expandedPasswordSsid;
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
    public event EventHandler? WifiOverlayRequested;
    public event EventHandler<(string Ssid, string? Passphrase)>? WifiConnectRequested;
    public event EventHandler? WifiDisconnectRequested;
    public event EventHandler? BluetoothClicked;
    public event EventHandler<bool>? BluetoothOverlayRequested;
    public event EventHandler<(BluetoothDeviceItem Device, bool Connect)>? BluetoothDeviceActionRequested;
    public event EventHandler? NightLightClicked;
    public event EventHandler<int>? NightLightStrengthChanged;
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

        string wifiSub = !c.WifiOn
            ? loc.T("Off")
            : (!string.IsNullOrWhiteSpace(c.WifiName) && !string.Equals(c.WifiName, "On", StringComparison.OrdinalIgnoreCase)
                ? c.WifiName
                : loc.T("On"));

        ApplyControlTileState(
            TileWifi, TileWifiIcon, TileWifiTitle, TileWifiSub,
            isActive: c.WifiOn,
            subtitle: wifiSub,
            TileWifiChevron);

        string btSub = !c.BluetoothAvailable
            ? loc.T("n/a")
            : (!c.BluetoothOn
                ? loc.T("Off")
                : (!string.IsNullOrWhiteSpace(c.ConnectedBluetoothName)
                    ? c.ConnectedBluetoothName
                    : loc.T("On")));

        ApplyControlTileState(
            TileBluetooth, TileBluetoothIcon, TileBluetoothTitle, TileBluetoothSub,
            isActive: c.BluetoothOn,
            subtitle: btSub,
            TileBluetoothChevron);

        string nlSub = c.NightLightOn ? $"{loc.T("On")} · {c.NightLightStrength}%" : loc.T("Off");
        ApplyControlTileState(
            TileNightLight, TileNightLightIcon, TileNightLightTitle, TileNightLightSub,
            isActive: c.NightLightOn,
            subtitle: nlSub,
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
        _activeOverlayKind = OverlayKind.Sound;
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
        _activeOverlayKind = OverlayKind.Power;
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
        _activeOverlayKind = OverlayKind.None;
        _expandedPasswordSsid = null;
        _overlaySettingsAction = null;
        _overlayRefreshAction = null;
        _overlayToggleAction = null;
        SmoothReveal.HideAnimated(ControlListOverlay, durationMs: 165, offsetY: 8.0, endScale: 0.96);
    }

    private void ShowWifiOverlay()
    {
        _activeOverlayKind = OverlayKind.Wifi;
        _expandedPasswordSsid = null;
        var loc = _lastLoc;
        bool wifiOn = _lastSnapshot?.WifiOn ?? false;
        if (wifiOn)
        {
            ShowLoadingOverlay(
                loc?.T("Wi-Fi") ?? "Wi-Fi",
                loc?.T("Scanning networks…") ?? "Scanning networks…",
                isOn: true,
                onToggle: () => WifiClicked?.Invoke(this, EventArgs.Empty),
                onRefresh: () => WifiOverlayRequested?.Invoke(this, EventArgs.Empty),
                settingsLabel: loc?.T("Windows settings") ?? "Windows settings",
                onSettingsClicked: () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:network-wifi"));
        }
        else
        {
            ShowWifiNetworksOverlay([], wifiOn: false, loc);
        }
        WifiOverlayRequested?.Invoke(this, EventArgs.Empty);
    }

    public void ShowWifiNetworksOverlay(IReadOnlyList<WifiNetworkInfo> networks, bool wifiOn, LocalizationService? loc)
    {
        loc ??= _lastLoc;
        _activeOverlayKind = OverlayKind.Wifi;

        ConfigureOverlayHeader(
            loc?.T("Wi-Fi") ?? "Wi-Fi",
            showToggle: true,
            isOn: wifiOn,
            onText: loc?.T("On") ?? "On",
            offText: loc?.T("Off") ?? "Off",
            onToggle: () => WifiClicked?.Invoke(this, EventArgs.Empty),
            onRefresh: () => WifiOverlayRequested?.Invoke(this, EventArgs.Empty),
            settingsLabel: loc?.T("Windows settings") ?? "Windows settings",
            onSettingsClicked: () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:network-wifi"));

        OverlayItemsPanel.Children.Clear();

        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var cardBg = (Brush)System.Windows.Application.Current.FindResource("SliderTrackBrush");
        var blueBrush = (Brush)System.Windows.Application.Current.FindResource("TileActiveBlueBrush");
        var borderBrush = (Brush)System.Windows.Application.Current.FindResource("DividerBrush");

        if (!wifiOn)
        {
            BuildOffStateCard(
                loc?.T("Wi-Fi is turned off") ?? "Wi-Fi is turned off",
                loc?.T("Turn on Wi-Fi") ?? "Turn on Wi-Fi",
                () => WifiClicked?.Invoke(this, EventArgs.Empty));
        }
        else if (networks.Count == 0)
        {
            OverlayItemsPanel.Children.Add(new TextBlock
            {
                Text = loc?.T("No Wi-Fi networks found nearby.") ?? "No Wi-Fi networks found nearby.",
                Foreground = subtleBrush,
                FontSize = 12,
                Margin = new Thickness(4, 14, 4, 0)
            });
        }
        else
        {
            foreach (var net in networks)
            {
                var card = new Border
                {
                    Background = net.IsConnected
                        ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x2C, 0x00, 0x78, 0xD4))
                        : cardBg,
                    BorderBrush = net.IsConnected ? blueBrush : borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var stack = new StackPanel();
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var wifiGlyph = new System.Windows.Shapes.Path
                {
                    Width = 14,
                    Height = 14,
                    Stretch = Stretch.Uniform,
                    Stroke = net.IsConnected ? Brushes.White : secondaryBrush,
                    StrokeThickness = 1.75,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = WifiGeometry,
                    Margin = new Thickness(0, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(wifiGlyph);

                var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(infoStack, 1);

                var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
                titleRow.Children.Add(new TextBlock
                {
                    Text = net.Ssid,
                    Foreground = primaryBrush,
                    FontWeight = net.IsConnected ? FontWeights.SemiBold : FontWeights.Medium,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (net.IsSecured)
                {
                    titleRow.Children.Add(new System.Windows.Shapes.Path
                    {
                        Width = 10,
                        Height = 10,
                        Stretch = Stretch.Uniform,
                        Stroke = subtleBrush,
                        StrokeThickness = 1.6,
                        Data = LockGeometry,
                        Margin = new Thickness(5, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                infoStack.Children.Add(titleRow);

                string sub = net.IsConnected
                    ? $"{(loc?.T("Connected") ?? "Connected")} · {net.SignalPercent}%"
                    : (net.HasProfile ? $"{(loc?.T("Saved") ?? "Saved")} · {net.SignalPercent}%" : $"{net.SignalPercent}%");
                infoStack.Children.Add(new TextBlock
                {
                    Text = sub,
                    Foreground = net.IsConnected ? ActiveTileSubBrush : subtleBrush,
                    FontSize = 10.5
                });
                row.Children.Add(infoStack);

                var actionBtn = new System.Windows.Controls.Button
                {
                    Content = net.IsConnected ? (loc?.T("Disconnect") ?? "Disconnect") : (loc?.T("Connect") ?? "Connect"),
                    Style = (Style)FindResource(net.IsConnected ? "OverlayActionBtnStyle" : "OverlayActionPrimaryBtnStyle"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                var capturedNet = net;
                actionBtn.Click += (_, _) =>
                {
                    if (capturedNet.IsConnected)
                    {
                        actionBtn.IsEnabled = false;
                        actionBtn.Content = loc?.T("Disconnecting…") ?? "Disconnecting…";
                        WifiDisconnectRequested?.Invoke(this, EventArgs.Empty);
                    }
                    else if (capturedNet.HasProfile || !capturedNet.IsSecured)
                    {
                        _expandedPasswordSsid = null;
                        actionBtn.IsEnabled = false;
                        actionBtn.Content = loc?.T("Connecting…") ?? "Connecting…";
                        WifiConnectRequested?.Invoke(this, (capturedNet.Ssid, null));
                    }
                    else
                    {
                        _expandedPasswordSsid = string.Equals(_expandedPasswordSsid, capturedNet.Ssid, StringComparison.Ordinal)
                            ? null
                            : capturedNet.Ssid;
                        ShowWifiNetworksOverlay(networks, wifiOn, loc);
                    }
                };
                Grid.SetColumn(actionBtn, 2);
                row.Children.Add(actionBtn);

                stack.Children.Add(row);

                if (string.Equals(_expandedPasswordSsid, net.Ssid, StringComparison.Ordinal) && !net.IsConnected)
                {
                    var keyRow = new Grid { Margin = new Thickness(0, 7, 0, 1) };
                    keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var pwBox = new PasswordBox
                    {
                        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x12, 0x12, 0x17)),
                        Foreground = Brushes.White,
                        BorderBrush = borderBrush,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(8, 4, 8, 4),
                        FontSize = 11.5
                    };
                    var connectWithKeyBtn = new System.Windows.Controls.Button
                    {
                        Content = loc?.T("Join") ?? "Join",
                        Style = (Style)FindResource("OverlayActionPrimaryBtnStyle"),
                        Margin = new Thickness(6, 0, 0, 0)
                    };
                    connectWithKeyBtn.Click += (_, _) =>
                    {
                        string key = pwBox.Password;
                        if (string.IsNullOrEmpty(key)) return;
                        _expandedPasswordSsid = null;
                        WifiConnectRequested?.Invoke(this, (capturedNet.Ssid, key));
                    };
                    Grid.SetColumn(pwBox, 0);
                    Grid.SetColumn(connectWithKeyBtn, 1);
                    keyRow.Children.Add(pwBox);
                    keyRow.Children.Add(connectWithKeyBtn);
                    stack.Children.Add(keyRow);
                }

                card.Child = stack;
                OverlayItemsPanel.Children.Add(card);
            }
        }

        OpenOverlayAnimated();
    }

    private void ShowBluetoothOverlay()
    {
        _activeOverlayKind = OverlayKind.Bluetooth;
        var loc = _lastLoc;
        bool btOn = _lastSnapshot?.BluetoothOn ?? false;
        if (btOn)
        {
            ShowLoadingOverlay(
                loc?.T("Bluetooth") ?? "Bluetooth",
                loc?.T("Loading devices…") ?? "Loading devices…",
                isOn: true,
                onToggle: () => BluetoothClicked?.Invoke(this, EventArgs.Empty),
                onRefresh: () => BluetoothOverlayRequested?.Invoke(this, true),
                settingsLabel: loc?.T("Windows settings") ?? "Windows settings",
                onSettingsClicked: () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:bluetooth"));
        }
        else
        {
            ShowBluetoothDevicesOverlay([], btOn: false, _lastSnapshot?.BluetoothAvailable ?? true, loc);
        }
        BluetoothOverlayRequested?.Invoke(this, false);
    }

    public void ShowBluetoothDevicesOverlay(
        IReadOnlyList<BluetoothDeviceItem> devices,
        bool btOn,
        bool btAvailable,
        LocalizationService? loc,
        string? statusNote = null)
    {
        loc ??= _lastLoc;
        _activeOverlayKind = OverlayKind.Bluetooth;

        ConfigureOverlayHeader(
            loc?.T("Bluetooth") ?? "Bluetooth",
            showToggle: btAvailable,
            isOn: btOn,
            onText: loc?.T("On") ?? "On",
            offText: loc?.T("Off") ?? "Off",
            onToggle: () => BluetoothClicked?.Invoke(this, EventArgs.Empty),
            onRefresh: () => BluetoothOverlayRequested?.Invoke(this, true),
            settingsLabel: loc?.T("Windows settings") ?? "Windows settings",
            onSettingsClicked: () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:bluetooth"));

        OverlayItemsPanel.Children.Clear();
        if (!string.IsNullOrWhiteSpace(statusNote))
        {
            OverlayItemsPanel.Children.Add(new TextBlock
            {
                Text = statusNote,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B)),
                FontSize = 11,
                Margin = new Thickness(2, 0, 2, 6),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var cardBg = (Brush)System.Windows.Application.Current.FindResource("SliderTrackBrush");
        var blueBrush = (Brush)System.Windows.Application.Current.FindResource("TileActiveBlueBrush");
        var borderBrush = (Brush)System.Windows.Application.Current.FindResource("DividerBrush");

        if (!btAvailable)
        {
            OverlayItemsPanel.Children.Add(new TextBlock
            {
                Text = loc?.T("Bluetooth adapter unavailable.") ?? "Bluetooth adapter unavailable.",
                Foreground = subtleBrush,
                FontSize = 12,
                Margin = new Thickness(4, 14, 4, 0)
            });
        }
        else if (!btOn)
        {
            BuildOffStateCard(
                loc?.T("Bluetooth is turned off") ?? "Bluetooth is turned off",
                loc?.T("Turn on Bluetooth") ?? "Turn on Bluetooth",
                () => BluetoothClicked?.Invoke(this, EventArgs.Empty));
        }
        else if (devices.Count == 0)
        {
            OverlayItemsPanel.Children.Add(new TextBlock
            {
                Text = loc?.T("No Bluetooth devices paired yet.") ?? "No Bluetooth devices paired yet.",
                Foreground = subtleBrush,
                FontSize = 12,
                Margin = new Thickness(4, 14, 4, 0)
            });
        }
        else
        {
            foreach (var dev in devices)
            {
                var card = new Border
                {
                    Background = dev.IsConnected
                        ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x2C, 0x00, 0x78, 0xD4))
                        : cardBg,
                    BorderBrush = dev.IsConnected ? blueBrush : borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var devIcon = new System.Windows.Shapes.Path
                {
                    Width = 14,
                    Height = 14,
                    Stretch = Stretch.Uniform,
                    Stroke = dev.IsConnected ? Brushes.White : secondaryBrush,
                    StrokeThickness = 1.75,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = string.Equals(dev.Category, "Audio", StringComparison.OrdinalIgnoreCase) ? HeadphonesGeometry : BluetoothGeometry,
                    Margin = new Thickness(0, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(devIcon);

                var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(infoStack, 1);
                infoStack.Children.Add(new TextBlock
                {
                    Text = dev.Name,
                    Foreground = primaryBrush,
                    FontWeight = dev.IsConnected ? FontWeights.SemiBold : FontWeights.Medium,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                string status = dev.IsConnected
                    ? $"{(loc?.T("Connected") ?? "Connected")} · {dev.Category}"
                    : (dev.IsPaired ? $"{(loc?.T("Paired") ?? "Paired")} · {dev.Category}" : (loc?.T("Available") ?? "Available"));
                infoStack.Children.Add(new TextBlock
                {
                    Text = status,
                    Foreground = dev.IsConnected ? ActiveTileSubBrush : subtleBrush,
                    FontSize = 10.5
                });
                row.Children.Add(infoStack);

                bool canAction = !dev.IsPaired || dev.Address != 0;
                if (canAction)
                {
                    var actionBtn = new System.Windows.Controls.Button
                    {
                        Content = dev.IsConnected
                            ? (loc?.T("Disconnect") ?? "Disconnect")
                            : (dev.IsPaired ? (loc?.T("Connect") ?? "Connect") : (loc?.T("Pair") ?? "Pair")),
                        Style = (Style)FindResource(dev.IsConnected ? "OverlayActionBtnStyle" : "OverlayActionPrimaryBtnStyle"),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 0, 0)
                    };
                    var captured = dev;
                    actionBtn.Click += (_, _) =>
                    {
                        actionBtn.IsEnabled = false;
                        actionBtn.Content = captured.IsConnected
                            ? (loc?.T("Disconnecting…") ?? "Disconnecting…")
                            : (loc?.T("Connecting…") ?? "Connecting…");
                        BluetoothDeviceActionRequested?.Invoke(this, (captured, !captured.IsConnected));
                    };
                    Grid.SetColumn(actionBtn, 2);
                    row.Children.Add(actionBtn);
                }

                card.Child = row;
                OverlayItemsPanel.Children.Add(card);
            }
        }

        OpenOverlayAnimated();
    }

    public void ShowNightLightOverlay()
    {
        var loc = _lastLoc;
        bool isOn = _lastSnapshot?.NightLightOn ?? false;
        int strength = _lastSnapshot?.NightLightStrength ?? 48;
        _activeOverlayKind = OverlayKind.NightLight;

        ConfigureOverlayHeader(
            loc?.T("Night light") ?? "Night light",
            showToggle: true,
            isOn: isOn,
            onText: loc?.T("On") ?? "On",
            offText: loc?.T("Off") ?? "Off",
            onToggle: () => NightLightClicked?.Invoke(this, EventArgs.Empty),
            onRefresh: null,
            settingsLabel: loc?.T("Windows settings") ?? "Windows settings",
            onSettingsClicked: () => OpenWindowsSettingsRequested?.Invoke(this, "ms-settings:nightlight"));

        OverlayItemsPanel.Children.Clear();

        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var cardBg = (Brush)System.Windows.Application.Current.FindResource("SliderTrackBrush");
        var borderBrush = (Brush)System.Windows.Application.Current.FindResource("DividerBrush");

        var card = new Border
        {
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 2, 0, 6)
        };

        var stack = new StackPanel();
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        topRow.Children.Add(new TextBlock
        {
            Text = loc?.T("Strength") ?? "Strength",
            Foreground = primaryBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        });
        var pctLabel = new TextBlock
        {
            Text = $"{strength}%",
            Foreground = primaryBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pctLabel, 1);
        topRow.Children.Add(pctLabel);
        stack.Children.Add(topRow);

        var whitePillBrush = (Brush)System.Windows.Application.Current.FindResource("WhitePillBgBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var inverseBrush = (Brush)System.Windows.Application.Current.FindResource("TextInverseBrush");

        var nlTrack = new Border
        {
            Height = 42,
            Background = cardBg,
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        nlTrack.SizeChanged += (_, _) =>
        {
            if (nlTrack.ActualWidth > 1 && nlTrack.ActualHeight > 1)
            {
                var clip = new RectangleGeometry(new Rect(0, 0, nlTrack.ActualWidth, nlTrack.ActualHeight), 12, 12);
                clip.Freeze();
                nlTrack.Clip = clip;
            }
        };

        var fillScale = new ScaleTransform(Math.Clamp(strength / 100.0, 0.0, 1.0), 1.0);
        var nlFill = new Border
        {
            Height = 42,
            Background = whitePillBrush,
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            RenderTransformOrigin = new System.Windows.Point(0.0, 0.5),
            RenderTransform = fillScale
        };

        var iconPath = new System.Windows.Shapes.Path
        {
            Width = 17,
            Height = 17,
            Stretch = Stretch.Uniform,
            Stroke = strength >= 8 ? inverseBrush : secondaryBrush,
            StrokeThickness = 1.85,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(13, 0, 0, 0),
            IsHitTestVisible = false,
            Data = MoonGeometry
        };

        var trackGrid = new Grid();
        trackGrid.Children.Add(nlFill);
        trackGrid.Children.Add(iconPath);
        nlTrack.Child = trackGrid;
        System.Windows.Automation.AutomationProperties.SetAutomationId(nlTrack, "NightLightStrengthBar");

        int currentVal = strength;
        bool isDraggingNl = false;

        void ApplyBarValue(int nextPct)
        {
            nextPct = Math.Clamp(nextPct, 0, 100);
            fillScale.ScaleX = nextPct / 100.0;
            pctLabel.Text = $"{nextPct}%";
            iconPath.Stroke = nextPct >= 8 ? inverseBrush : secondaryBrush;

            if (nextPct == currentVal) return;
            currentVal = nextPct;

            if (_lastSnapshot is not null)
            {
                _lastSnapshot = _lastSnapshot with { NightLightOn = true, NightLightStrength = nextPct };
                ApplyControlTileState(
                    TileNightLight, TileNightLightIcon, TileNightLightTitle, TileNightLightSub,
                    isActive: true,
                    subtitle: $"{(loc?.T("On") ?? "On")} · {nextPct}%",
                    TileNightLightChevron);
                OverlayToggleBtn.Content = loc?.T("On") ?? "On";
                OverlayToggleBtn.Style = (Style)FindResource("OverlayActionPrimaryBtnStyle");
                OverlayToggleBtn.Background = (Brush)System.Windows.Application.Current.FindResource("TileActiveBlueBrush");
                OverlayToggleBtn.Foreground = Brushes.White;
            }
            NightLightStrengthChanged?.Invoke(this, nextPct);
        }

        void UpdateFromPointer(System.Windows.Input.MouseEventArgs e)
        {
            double w = Math.Max(1.0, nlTrack.ActualWidth);
            double x = e.GetPosition(nlTrack).X;
            ApplyBarValue((int)Math.Round(Math.Clamp(x / w, 0.0, 1.0) * 100.0));
        }

        nlTrack.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            isDraggingNl = true;
            nlTrack.CaptureMouse();
            UpdateFromPointer(e);
        };
        nlTrack.MouseMove += (_, e) =>
        {
            if (isDraggingNl && e.LeftButton == MouseButtonState.Pressed) UpdateFromPointer(e);
        };
        nlTrack.MouseLeftButtonUp += (_, e) =>
        {
            if (!isDraggingNl) return;
            isDraggingNl = false;
            nlTrack.ReleaseMouseCapture();
            UpdateFromPointer(e);
        };
        nlTrack.LostMouseCapture += (_, _) => isDraggingNl = false;
        nlTrack.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            ApplyBarValue(currentVal + (e.Delta > 0 ? 4 : -4));
        };

        stack.Children.Add(nlTrack);

        stack.Children.Add(new TextBlock
        {
            Text = loc?.T("Warmer colors reduce blue light directly in Windows display.") ?? "Warmer colors reduce blue light directly in Windows display.",
            Foreground = subtleBrush,
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        });

        card.Child = stack;
        OverlayItemsPanel.Children.Add(card);

        OpenOverlayAnimated();
    }

    private void ShowLoadingOverlay(
        string title,
        string statusText,
        bool isOn,
        Action onToggle,
        Action onRefresh,
        string settingsLabel,
        Action onSettingsClicked)
    {
        ConfigureOverlayHeader(
            title,
            showToggle: true,
            isOn: isOn,
            onText: _lastLoc?.T("On") ?? "On",
            offText: _lastLoc?.T("Off") ?? "Off",
            onToggle: onToggle,
            onRefresh: onRefresh,
            settingsLabel: settingsLabel,
            onSettingsClicked: onSettingsClicked);

        OverlayItemsPanel.Children.Clear();
        OverlayItemsPanel.Children.Add(new TextBlock
        {
            Text = statusText,
            Foreground = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush"),
            FontSize = 12,
            Margin = new Thickness(4, 16, 4, 0)
        });
        OpenOverlayAnimated();
    }

    private void ConfigureOverlayHeader(
        string title,
        bool showToggle,
        bool isOn,
        string onText,
        string offText,
        Action? onToggle,
        Action? onRefresh,
        string? settingsLabel,
        Action? onSettingsClicked)
    {
        OverlayTitleText.Text = title;
        _overlayRefreshAction = onRefresh;
        OverlayRefreshBtn.Visibility = onRefresh is not null ? Visibility.Visible : Visibility.Collapsed;

        _overlayToggleAction = onToggle;
        if (showToggle && onToggle is not null)
        {
            OverlayToggleBtn.Content = isOn ? onText : offText;
            OverlayToggleBtn.Style = (Style)FindResource(isOn ? "OverlayActionPrimaryBtnStyle" : "OverlayActionBtnStyle");
            OverlayToggleBtn.Background = isOn
                ? (Brush)System.Windows.Application.Current.FindResource("TileActiveBlueBrush")
                : (Brush)System.Windows.Application.Current.FindResource("SliderTrackBrush");
            OverlayToggleBtn.Foreground = isOn
                ? Brushes.White
                : (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
            OverlayToggleBtn.Visibility = Visibility.Visible;
        }
        else
        {
            OverlayToggleBtn.Visibility = Visibility.Collapsed;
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
    }

    private void BuildOffStateCard(string message, string ctaText, Action onTurnOn)
    {
        var card = new Border
        {
            Background = (Brush)System.Windows.Application.Current.FindResource("SliderTrackBrush"),
            BorderBrush = (Brush)System.Windows.Application.Current.FindResource("DividerBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 16, 14, 16),
            Margin = new Thickness(0, 4, 0, 6)
        };
        var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush"),
            FontSize = 12,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        });
        var btn = new System.Windows.Controls.Button
        {
            Content = ctaText,
            Style = (Style)FindResource("OverlayActionPrimaryBtnStyle"),
            Padding = new Thickness(14, 6, 14, 6),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        btn.Click += (_, _) => onTurnOn();
        sp.Children.Add(btn);
        card.Child = sp;
        OverlayItemsPanel.Children.Add(card);
    }

    private void OpenOverlayAnimated()
    {
        if (!_isOverlayOpen)
        {
            _isOverlayOpen = true;
            SmoothReveal.ShowAnimated(ControlListOverlay, durationMs: 210, offsetY: 10.0, startScale: 0.95);
        }
        else
        {
            ControlListOverlay.Visibility = Visibility.Visible;
            ControlListOverlay.Opacity = 1.0;
        }
        SmoothReveal.StaggerChildren(
            OverlayItemsPanel,
            stepMs: 16,
            maxTotalStaggerMs: 90,
            durationMs: 185,
            offsetY: 6.0,
            startScale: 0.97);
    }

    public bool IsWifiOverlayOpen => _isOverlayOpen && _activeOverlayKind == OverlayKind.Wifi;
    public bool IsBluetoothOverlayOpen => _isOverlayOpen && _activeOverlayKind == OverlayKind.Bluetooth;
    public bool IsNightLightOverlayOpen => _isOverlayOpen && _activeOverlayKind == OverlayKind.NightLight;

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
        ConfigureOverlayHeader(
            title,
            showToggle: false,
            isOn: false,
            onText: "On",
            offText: "Off",
            onToggle: null,
            onRefresh: null,
            settingsLabel: settingsLabel,
            onSettingsClicked: onSettingsClicked);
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

        OpenOverlayAnimated();
    }

    private void OverlayRefreshBtn_Click(object sender, RoutedEventArgs e) => _overlayRefreshAction?.Invoke();
    private void OverlayToggleBtn_Click(object sender, RoutedEventArgs e) => _overlayToggleAction?.Invoke();

    private void NightLightChevronBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ShowNightLightOverlay();
    }

    private void TileNightLight_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowNightLightOverlay();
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
