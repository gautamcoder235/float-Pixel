using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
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

        VolumePctText.Text = $"{c.VolumePercent}%";
        VolumeFill.Height = Math.Clamp(c.VolumePercent / 100.0 * 164.0, 4, 164);

        BrightnessPctText.Text = $"{c.BrightnessPercent}%";
        BrightnessFill.Height = Math.Clamp(c.BrightnessPercent / 100.0 * 164.0, 4, 164);

        var activeTile = (Brush)System.Windows.Application.Current.FindResource("TileActiveBlueBrush");
        var idleTile = (Brush)System.Windows.Application.Current.FindResource("TileSurfaceBrush");

        TileWifiSub.Text = loc.T(c.WifiOn ? "On" : "Off");
        TileWifi.Background = c.WifiOn ? activeTile : idleTile;

        TileBluetoothSub.Text = c.BluetoothAvailable ? loc.T(c.BluetoothOn ? "On" : "Off") : loc.T("n/a");
        TileBluetooth.Background = c.BluetoothOn ? activeTile : idleTile;

        TileFocusSub.Text = focusActive ? loc.T("focus") : loc.T("Off");
        TileMuteSub.Text = c.IsMuted ? loc.T("Muted") : loc.T("Sound on");
        TileSoundSub.Text = c.DefaultSpeakerName;

        SetPowerPill(PowerBatteryBtn, c.PowerMode == PowerModeKind.Battery);
        SetPowerPill(PowerBalancedBtn, c.PowerMode == PowerModeKind.Balanced);
        SetPowerPill(PowerPerfBtn, c.PowerMode == PowerModeKind.Performance);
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
        ControlListOverlay.Visibility = Visibility.Collapsed;
        OverlayItemsPanel.Children.Clear();
        _overlaySettingsAction = null;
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
                    HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                if (item.IsActive)
                {
                    btn.Background = activeTileBrush;
                }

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

        ControlListOverlay.Visibility = Visibility.Visible;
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
        => ApplyVerticalPill(BrightnessTrack, e, pct => BrightnessChanged?.Invoke(this, pct), BrightnessPctText, BrightnessFill);

    private void BrightnessTrack_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            ApplyVerticalPill(BrightnessTrack, e, pct => BrightnessChanged?.Invoke(this, pct), BrightnessPctText, BrightnessFill);
    }

    private void VolumeTrack_Mouse(object sender, MouseButtonEventArgs e)
        => ApplyVerticalPill(VolumeTrack, e, pct => VolumeChanged?.Invoke(this, pct), VolumePctText, VolumeFill);

    private void VolumeTrack_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            ApplyVerticalPill(VolumeTrack, e, pct => VolumeChanged?.Invoke(this, pct), VolumePctText, VolumeFill);
    }

    private static void ApplyVerticalPill(Border track, System.Windows.Input.MouseEventArgs e, Action<int> apply, TextBlock label, Border fill)
    {
        var pos = e.GetPosition(track);
        int pct = (int)Math.Clamp(Math.Round((1.0 - pos.Y / track.ActualHeight) * 100.0), 0, 100);
        label.Text = $"{pct}%";
        fill.Height = Math.Clamp(pct / 100.0 * track.ActualHeight, 4, track.ActualHeight);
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
