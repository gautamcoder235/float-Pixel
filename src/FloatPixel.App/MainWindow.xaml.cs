using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FloatPixel.Core.Entitlement;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Motion;
using FloatPixel.Core.Scene;
using FloatPixel.Core.Services;
using FloatPixel.Core.Settings;
using FloatPixel.Helpers;
using FloatPixel.Views;
using FloatPixel.Views.Panels;
using Windows.Devices.Radios;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;

namespace FloatPixel;

public partial class MainWindow : Window
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_TOGGLE = 1;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WDA_NONE = 0x00000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    private readonly NotchSettings _settings;
    private readonly LocalizationService _loc = new();
    private readonly ClipboardHistoryService _clipboard = new();
    private readonly ShelfService _shelf = new();
    private readonly SystemMetricsService _metrics = new();
    private readonly MediaSessionService _media = new();
    private readonly SystemControlService _controls = new();
    private readonly WeatherService _weather = new();
    private readonly AgentMonitorService _agents = new();
    private readonly NotificationService _notifications = new();
    private readonly DeckServerService _deck = new();
    private readonly ObsWebSocketService _obs = new();
    private readonly ScreenRecorderService _recorder = new();
    private readonly TwitchChatService _twitchChat = new();
    private readonly WindowEnumeratorService _windowEnumerator = new();
    private readonly StartupService _startup = new();
    private readonly PrivacySensorService _privacy = new();
    private readonly DownloadsWatcherService _downloads = new();
    private readonly InputEventService _inputEvents = new();
    private readonly AudioMeterService _audioMeter = new();
    private readonly DiscordRpcService _discord = new();

    private bool EffectiveReduceMotion => _settings.ReduceMotion ?? !SystemParameters.ClientAreaAnimation;
    private readonly SpringChannel _expandMorphSpring = new(0.0);
    private readonly SpringChannel _compactWidthSpring = new(MotionSpec.CompactWidth);
    private readonly SpringChannel _hudMorphSpring = new(0.0);
    private readonly SpringChannel _slimMorphSpring = new(0.0);
    private readonly SpringChannel _hoverBreathSpring = new(0.0);
    private readonly SpringChannel _shellOpacitySpring = new(1.0);
    private readonly SpringChannel _ambientOpacitySpring = new(0.0);
    private readonly SpringChannel _tabProgressSpring = new(1.0);
    private readonly SpringChannel _tabDotXSpring = new(0.0);
    private readonly Dictionary<UIElement, (TranslateTransform Slide, ScaleTransform Scale)> _panelTransforms = new();
    private UIElement? _incomingTabView;
    private UIElement? _outgoingTabView;
    private int _tabSlideDir = 1;

    private static readonly SolidColorBrush CameraPrivacyBrush = CreateFrozenBrush(34, 197, 94);
    private static readonly SolidColorBrush MicPrivacyBrush = CreateFrozenBrush(245, 158, 11);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        => CreateFrozenBrush(Color.FromRgb(r, g, b));

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _hoverOpenTimer;
    private readonly DispatcherTimer _hoverCloseTimer;
    private readonly DispatcherTimer _hudHideTimer;
    private readonly DispatcherTimer _expandedToastHideTimer;
    private readonly Border[] _vizBars;
    private readonly ScaleTransform[] _vizScales;
    private bool _isExpandedToastVisible;

    private double _vizPhaseRad;
    private readonly double[] _vizSmoothedLevels = [0.22, 0.22, 0.22, 0.22, 0.22];
    private bool _showVisualizer;
    private Brush? _lastVizBrush;
    private bool _isMusicPlaying;
    private bool _isCompactHovered;
    private bool _hasActiveDownload;
    private ActiveDownloadInfo? _lastActiveDownload;
    private bool _isMediaRefreshRunning;
    private bool _mediaRefreshQueued;
    private static readonly BitmapImage DefaultCompactLogo = CreateDefaultCompactLogo();
    private SystemMetricsSnapshot? _lastMetricsSnap;
    private int _lastTabIndex;
    private bool _isTickRunning;
    private bool _isBreakPhase;
    private bool _isAgentScanRunning;
    private int _tickCounter;
    private System.Windows.Forms.Screen? _lastActiveScreen;
    private bool _isSpringActive;
    private bool _hasSlidingTabInit;
    private bool _isPrivacyDotVisible;
    private bool _isVisualizerVisible;
    private bool _isUnreadBadgeVisible;
    private bool _isHidingIsland;
    private string _lastCompactModeKey = string.Empty;
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;
    private long _lastRenderTicks;
    private bool _isExpanded;
    private bool _isSlim;
    private bool _isHudActive;
    private bool _isHudNotification;
    private AppNotificationItem? _activeNotificationPopupItem;
    private bool _isInitializingUi = true;
    private bool _hiddenByFullscreen;
    private bool _manuallyHidden;
    private int _focusRemainingSeconds;
    private bool _focusRunning;
    private string _clipFilter = "All";
    private IntPtr _hwnd;
    private byte[]? _lastThumbBytes;
    private Brush? _mediaAlbumBrush;
    private ImageSource? _mediaAlbumBmp;
    private MediaStateSnapshot? _lastMedia;
    private WeatherSnapshot? _lastWeather;
    private IReadOnlyList<AgentActivityItem>? _latestAgents;
    private uint _lastClipboardSequenceNumber;
    private bool _isClipboardReadScheduled;
    private ObsRecordStatus? _lastObsStatus;
    private int? _lastObservedVolume;
    private bool? _lastObservedMute;
    private string? _lastActiveChatChannel;
    private SettingsWindow? _settingsWindow;
    private GamerStripWindow? _gamerStrip;
    private CustomTaskbarWindow? _customTaskbar;
    private LiveWallpaperWindow? _liveWallpaper;
    private CardPanel _activePanel = CardPanel.Media;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    public LocalizationService Localization => _loc;
    public NotchSettings Settings => _settings;
    public bool IsFocusRunning => _focusRunning;
    public bool IsFocusMidSession =>
        !_focusRunning &&
        _focusRemainingSeconds > 0 &&
        _focusRemainingSeconds < Math.Max(1, _settings.FocusMinutes) * 60;
    public bool IsObsConnected => _obs.IsConnected;
    public bool IsObsRecording => (_lastObsStatus?.IsRecording ?? false) || _recorder.IsRecording;

    public MainWindow()
    {
        InitializeComponent();
        SmoothReveal.RegisterGlobalPopupAnimations();
        _ = FreeEditionEntitlement.Instance.IsPermanentlyFree;

        _settings = SettingsStore.Load();
        _settings.RunAtStartup = _startup.IsEnabled();
        _loc.Initialize(Assembly.GetExecutingAssembly(), _settings.Language);
        _clipboard.Load(_settings.ClipboardKeepHours, _settings.ClipboardHistorySize);
        _clipboard.SyncSnippets(_settings);
        _shelf.Load();

        ApplyThemeAndFontTokens();
        ApplyLocalizedChrome();
        WirePanelEvents();

        _focusRemainingSeconds = Math.Max(1, _settings.FocusMinutes) * 60;
        PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, _focusRunning);
        PanelWidgets.BuildCalendar(GetAccentBrush(), _loc);
        PanelWidgets.ApplyWidgetOptions(_settings, _loc);
        PanelWidgets.SetNoteText(_settings.NoteText);
        PanelSettings.RefreshUi();
        PanelWeb.Bind(_settings, _loc, () => SettingsStore.Save(_settings));
        PanelLauncher.BindSlots(_settings, _loc, () => SettingsStore.Save(_settings));
        PanelShelf.Refresh(_shelf.Items, _loc);
        PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
        UpdateNotificationsBadge();
        PanelDeck.UpdateState(_deck.IsRunning, _deck.EndpointUrl, _settings.NotifyPort, bindFailed: false, _loc);
        RefreshChatPanel();

        _deck.CommandReceived += cmd => Dispatcher.Invoke(() => HandleDeckCommand(cmd));
        _deck.AgentWebhookReceived += (source, name, body) => Dispatcher.InvokeAsync(() => OnAgentWebhookReceived(source, name, body));
        _deck.NotificationWebhookReceived += (app, title, body, aumid) => Dispatcher.InvokeAsync(() => OnNotificationWebhookReceived(app, title, body, aumid));
        _agents.AttentionRequested += ag => Dispatcher.InvokeAsync(() =>
        {
            if (!_settings.AgentsEnabled) return;
            RaiseNotification(ag.Name, ag.Workspace, ag.CurrentAction, HudKind.Notification, showHud: true, playSound: _settings.NotifySound);
        });
        _agents.SessionCompleted += ag => Dispatcher.InvokeAsync(() =>
        {
            if (!_settings.AgentsEnabled || !_settings.AgentsNotifyDone) return;
            RaiseNotification(ag.Name, ag.Workspace, _loc.T("Finished just now"), HudKind.Notification, showHud: true, playSound: _settings.NotifySound);
        });
        _obs.RecordStatusChanged += (_, status) => Dispatcher.Invoke(() => OnObsRecordStatusChanged(status));
        _twitchChat.MessageReceived += (_, msg) => Dispatcher.Invoke(() => OnTwitchChatMessage(msg));
        _twitchChat.StateChanged += (_, _) => Dispatcher.Invoke(RefreshChatPanel);
        _downloads.IsEnabled = _settings.WatchDownloads;
        _downloads.DownloadCompleted += (path, name) => Dispatcher.Invoke(() => OnDownloadCompleted(path, name));
        _discord.StateChanged += (_, discordSnap) => Dispatcher.InvokeAsync(() => OnDiscordStateChanged(discordSnap));
        _media.MediaChanged += (_, _) => _ = Dispatcher.InvokeAsync(() => RefreshMediaOnlyAsync());
        _ = _media.StartListeningAsync();
        PanelCall.ApplyDiscordSnapshot(_discord.GetSnapshot(), _loc);

        var startPanel = ParsePanel(_settings.OpenOn.Equals("music", StringComparison.OrdinalIgnoreCase)
            ? nameof(CardPanel.Media)
            : _settings.LastPanel);
        if (startPanel == CardPanel.Chat && !_settings.ChatEnabled)
        {
            startPanel = CardPanel.Media;
        }
        OpenPanel(startPanel, expandIfCollapsed: false);

        _hoverOpenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.HoverDelayMs, 50, 1000)) };
        _hoverOpenTimer.Tick += (_, _) => { _hoverOpenTimer.Stop(); SetExpanded(true); };

        _hoverCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MotionSpec.HoverCloseDelayMs) };
        _hoverCloseTimer.Tick += (_, _) =>
        {
            _hoverCloseTimer.Stop();
            if (!IsMouseOver && !IsEditingTextInput()) SetExpanded(false);
        };

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MotionSpec.HudHoldMs) };
        _hudHideTimer.Tick += (_, _) =>
        {
            _hudHideTimer.Stop();
            _isHudActive = false;
            _isHudNotification = false;
            _activeNotificationPopupItem = null;
            if (!_isExpanded) ApplyCollapsedVisualState();
        };

        _expandedToastHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MotionSpec.HudHoldMs) };
        _expandedToastHideTimer.Tick += (_, _) =>
        {
            _expandedToastHideTimer.Stop();
            DismissExpandedToast();
        };

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tickTimer.Tick += async (_, _) => await OnTickAsync();
        _tickTimer.Start();

        _vizBars = [VizBar0, VizBar1, VizBar2, VizBar3, VizBar4];
        _vizScales = [VizScale0, VizScale1, VizScale2, VizScale3, VizScale4];

        _isInitializingUi = false;
        Loaded += async (_, _) =>
        {
            if (!EffectiveReduceMotion)
            {
                _shellOpacitySpring.Snap(0.0);
                ApplyCollapsedVisualState();
                SmoothReveal.Reveal(
                    HaloInner,
                    delayMs: 0,
                    durationMs: 260,
                    offsetY: -8.0,
                    offsetX: 0.0,
                    startScale: 0.92,
                    origin: new System.Windows.Point(0.5, 0));
            }
            else
            {
                ApplyCollapsedVisualState();
            }
            RepositionIsland();
            SyncCompanionWindows();
            _ = SyncObsConnectionAsync();
            _ = SyncChatConnectionAsync();
            _discord.AutoConnectIfConfigured(_settings);
            if (_settings.AgentsEnabled && !_deck.IsRunning)
            {
                _deck.Start(_settings.NotifyPort);
                PanelDeck.UpdateState(_deck.IsRunning, _deck.EndpointUrl, _settings.NotifyPort, bindFailed: false, _loc);
            }
            if (!_settings.HasShownWelcome)
            {
                _settings.HasShownWelcome = true;
                SettingsStore.Save(_settings);
                _ = Dispatcher.InvokeAsync(
                    () => ShowHud(HudKind.Welcome, "Float Pixel", _loc.T("Hover or Ctrl+Alt+N")),
                    DispatcherPriority.Background);
            }
            if (_settings.AgentsEnabled) _ = RefreshAgentsSnapshotAsync();
            if (_settings.ClipboardEnabled) _ = CaptureClipboardChangeAsync();
            await OnTickAsync();
        };
    }

    private void WirePanelEvents()
    {
        PanelMedia.PreviousClicked += async (_, _) => { await _media.PreviousTrackAsync(); await RefreshMediaOnlyAsync(); };
        PanelMedia.PlayPauseClicked += async (_, _) => { await _media.TogglePlayPauseAsync(); await RefreshMediaOnlyAsync(); };
        PanelMedia.NextClicked += async (_, _) => { await _media.NextTrackAsync(); await RefreshMediaOnlyAsync(); };
        PanelMedia.VolumeChanged += (_, pct) =>
        {
            if (_isInitializingUi || !_isExpanded) return;
            _controls.SetVolumeQueued(pct);
            _lastObservedVolume = pct;
        };
        PanelMedia.SeekRequested += async (_, ratio) =>
        {
            if (_lastMedia is { HasSession: true } media && media.Duration > TimeSpan.Zero)
            {
                var target = TimeSpan.FromTicks((long)(media.Duration.Ticks * Math.Clamp(ratio, 0.0, 1.0)));
                await _media.SeekAsync(target);
                await RefreshMediaOnlyAsync();
            }
        };
        PanelMedia.MusicMuteToggled += async (_, _) =>
        {
            _controls.ToggleSpeakerMute();
            await RefreshControlsAsync(showVolumeHudOnChange: true);
        };

        PanelWeb.Bind(_settings, _loc, () => SettingsStore.Save(_settings));

        PanelNotifications.ClearClicked += (_, _) =>
        {
            _notifications.Clear();
            PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
            UpdateNotificationsBadge();
        };
        PanelNotifications.RemoveRequested += (_, id) =>
        {
            if (_notifications.Remove(id))
            {
                PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
                UpdateNotificationsBadge();
            }
        };
        PanelNotifications.OpenNotificationRequested += (_, item) => OpenNotificationApp(item);

        PanelShelf.SendToPhoneClicked += (_, _) => OpenPanel(CardPanel.Deck);
        PanelShelf.AddFilesRequested += (_, paths) =>
        {
            _shelf.AddPaths(paths);
            PanelShelf.Refresh(_shelf.Items, _loc);
        };
        PanelShelf.ClearClicked += (_, _) =>
        {
            _shelf.Clear();
            PanelShelf.Refresh(_shelf.Items, _loc);
        };
        PanelShelf.OpenFileRequested += (_, path) =>
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
        };
        PanelShelf.OpenFolderRequested += (_, item) =>
        {
            try
            {
                if (File.Exists(item.FullPath))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FullPath}\"") { UseShellExecute = true });
                }
                else if (Directory.Exists(item.FullPath))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.FullPath}\"") { UseShellExecute = true });
                }
            }
            catch { }
        };
        PanelShelf.RemoveRequested += (_, item) =>
        {
            _shelf.Remove(item.FullPath);
            PanelShelf.Refresh(_shelf.Items, _loc);
        };

        PanelClipboard.FilterChanged += (_, f) =>
        {
            _clipFilter = f;
            PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        };
        PanelClipboard.ClearClicked += (_, _) =>
        {
            _clipboard.Clear();
            PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        };
        PanelClipboard.CopyItemRequested += (_, item) =>
        {
            try
            {
                if (item.IsImage && !string.IsNullOrEmpty(item.ImagePath) && File.Exists(item.ImagePath))
                {
                    var bmp = LoadBitmap(File.ReadAllBytes(item.ImagePath));
                    if (bmp is not null) System.Windows.Clipboard.SetImage(bmp);
                }
                else
                {
                    System.Windows.Clipboard.SetText(item.Text);
                }
                ShowHud(HudKind.Copied, _loc.T("On the clipboard: {0}", _loc.T(item.KindLabel)), string.Empty);
            }
            catch { }
        };
        PanelClipboard.PinToggled += (_, item) =>
        {
            _clipboard.TogglePin(item.Id);
            PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        };
        PanelClipboard.RemoveRequested += (_, item) =>
        {
            _clipboard.Remove(item.Id, _settings);
            PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        };
        PanelClipboard.OcrRequested += async (_, item) => await RunClipboardOcrAsync(item);
        PanelClipboard.LayoutToggled += (_, isList) =>
        {
            _settings.ClipboardList = isList;
            SettingsStore.Save(_settings);
        };

        PanelWidgets.OpenNotificationsRequested += (_, _) => OpenPanel(CardPanel.Notifications);
        PanelWidgets.TimerToggleRequested += (_, _) => ToggleFocusTimer();
        PanelWidgets.TimerMinusRequested += (_, _) =>
        {
            _settings.FocusMinutes = Math.Max(5, _settings.FocusMinutes - 5);
            _focusRemainingSeconds = _settings.FocusMinutes * 60;
            PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, _focusRunning);
            SettingsStore.Save(_settings);
        };
        PanelWidgets.TimerPlusRequested += (_, _) =>
        {
            _settings.FocusMinutes = Math.Min(90, _settings.FocusMinutes + 5);
            _focusRemainingSeconds = _settings.FocusMinutes * 60;
            PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, _focusRunning);
            SettingsStore.Save(_settings);
        };
        PanelWidgets.NoteSaved += (_, note) =>
        {
            _settings.NoteText = note;
            SettingsStore.Save(_settings);
        };
        PanelWidgets.WidgetSizeChanged += (_, size) =>
        {
            _settings.WidgetSize = size;
            PanelWidgets.ApplyWidgetOptions(_settings, _loc);
            SettingsStore.Save(_settings);
        };

        PanelControls.BrightnessChanged += (_, pct) =>
        {
            _controls.SetBrightnessQueued(pct);
        };
        PanelControls.VolumeChanged += (_, pct) =>
        {
            _controls.SetVolumeQueued(pct);
            _lastObservedVolume = pct;
            PanelMedia.UpdateVolume(pct);
        };
        PanelControls.WifiClicked += async (_, _) =>
        {
            await _controls.ToggleRadioAsync(RadioKind.WiFi);
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            if (PanelControls.IsWifiOverlayOpen)
            {
                var nets = snap.WifiOn ? await _controls.ScanWifiNetworksAsync(forceScan: true) : [];
                PanelControls.ShowWifiNetworksOverlay(nets, snap.WifiOn, _loc);
            }
        };
        PanelControls.WifiOverlayRequested += async (_, _) =>
        {
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            var nets = snap.WifiOn ? await _controls.ScanWifiNetworksAsync(forceScan: true) : [];
            if (PanelControls.IsWifiOverlayOpen)
            {
                PanelControls.ShowWifiNetworksOverlay(nets, snap.WifiOn, _loc);
            }
        };
        PanelControls.WifiConnectRequested += async (_, req) =>
        {
            await _controls.ConnectWifiAsync(req.Ssid, req.Passphrase);
            await Task.Delay(750);
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            if (PanelControls.IsWifiOverlayOpen)
            {
                var nets = await _controls.ScanWifiNetworksAsync(forceScan: false);
                PanelControls.ShowWifiNetworksOverlay(nets, snap.WifiOn, _loc);
            }
        };
        PanelControls.WifiDisconnectRequested += async (_, _) =>
        {
            await _controls.DisconnectWifiAsync();
            await Task.Delay(350);
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            if (PanelControls.IsWifiOverlayOpen)
            {
                var nets = await _controls.ScanWifiNetworksAsync(forceScan: false);
                PanelControls.ShowWifiNetworksOverlay(nets, snap.WifiOn, _loc);
            }
        };
        PanelControls.BluetoothClicked += async (_, _) =>
        {
            await _controls.ToggleRadioAsync(RadioKind.Bluetooth);
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            if (PanelControls.IsBluetoothOverlayOpen)
            {
                var devs = snap.BluetoothOn ? await _controls.ListBluetoothDevicesAsync(includeDiscoverable: false) : [];
                PanelControls.ShowBluetoothDevicesOverlay(devs, snap.BluetoothOn, snap.BluetoothAvailable, _loc);
            }
        };
        PanelControls.BluetoothOverlayRequested += async (_, includeDiscoverable) =>
        {
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            var devs = snap.BluetoothOn ? await _controls.ListBluetoothDevicesAsync(includeDiscoverable) : [];
            if (PanelControls.IsBluetoothOverlayOpen)
            {
                PanelControls.ShowBluetoothDevicesOverlay(devs, snap.BluetoothOn, snap.BluetoothAvailable, _loc);
            }
        };
        PanelControls.BluetoothDeviceActionRequested += async (_, req) =>
        {
            await _controls.SetBluetoothDeviceConnectedAsync(req.Device, req.Connect);
            await Task.Delay(450);
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            if (PanelControls.IsBluetoothOverlayOpen)
            {
                var devs = await _controls.ListBluetoothDevicesAsync(includeDiscoverable: false);
                PanelControls.ShowBluetoothDevicesOverlay(devs, snap.BluetoothOn, snap.BluetoothAvailable, _loc);
            }
        };
        PanelControls.NightLightClicked += async (_, _) =>
        {
            if (!_controls.ToggleNightLight())
            {
                Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true });
                return;
            }
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            if (PanelControls.IsNightLightOverlayOpen)
            {
                PanelControls.ShowNightLightOverlay();
            }
        };
        PanelControls.NightLightStrengthChanged += async (_, pct) =>
        {
            _controls.SetNightLightStrength(pct);
            var snap = await _controls.ReadSnapshotAsync();
            PanelControls.ApplySnapshot(snap, _focusRunning, _loc);
        };
        PanelControls.FocusClicked += (_, _) => ToggleFocusTimer();
        PanelControls.MuteClicked += async (_, _) =>
        {
            _controls.ToggleSpeakerMute();
            await RefreshControlsAsync(showVolumeHudOnChange: true);
        };
        PanelControls.SoundClicked += (_, _) => Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        PanelControls.PowerModeClicked += async (_, mode) => { _controls.SetPowerMode(mode); await RefreshControlsAsync(); };
        PanelControls.OutputDeviceSelected += async (_, idOrName) =>
        {
            if (_controls.SetDefaultOutputDevice(idOrName) || _controls.SetDefaultOutputDeviceByName(idOrName))
            {
                await RefreshControlsAsync();
                ShowHud(HudKind.DeviceConnected, _loc.T("Switch audio output"), string.Empty);
            }
        };
        PanelControls.PowerPlanSelected += async (_, id) =>
        {
            if (Enum.TryParse<PowerModeKind>(id, ignoreCase: true, out var mode))
            {
                _controls.SetPowerMode(mode);
                await RefreshControlsAsync();
            }
        };
        PanelControls.OpenWindowsSettingsRequested += (_, uri) =>
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        };

        PanelLauncher.ScreenshotClicked += async (_, _) => await CaptureScreenshotAsync();
        PanelLauncher.SnipClicked += async (_, _) => await CaptureRegionSnipAsync();
        PanelLauncher.RecordClicked += async (_, _) => await ToggleRecordActionAsync();
        PanelLauncher.CleanRamClicked += (_, _) => RunCleanRam();

        PanelDeck.ToggleClicked += (_, _) => ToggleDeck();
        PanelDeck.GetAppClicked += (_, _) =>
        {
            if (!_deck.IsRunning) ToggleDeck();
            if (_deck.IsRunning) Process.Start(new ProcessStartInfo($"http://127.0.0.1:{_settings.NotifyPort}/") { UseShellExecute = true });
        };

        PanelCall.MicToggleClicked += async (_, _) =>
        {
            _controls.ToggleMicMute();
            var snap = await _controls.ReadSnapshotAsync();
            ApplyControlSnapshot(snap);
            ShowHud(
                snap.IsMicMuted ? HudKind.MicMuted : HudKind.MicLive,
                _loc.T(snap.IsMicMuted ? "Microphone muted" : "Microphone on"),
                string.Empty);
        };
        PanelCall.TestSpeakerClicked += (_, _) => SystemSounds.Asterisk.Play();
        PanelCall.TestMicClicked += (_, _) => Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        PanelCall.CheckCameraClicked += (_, _) => Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true });
        PanelCall.DiscordConnectClicked += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_settings.DiscordClientId))
            {
                OpenSettingsWindow("Calls");
            }
            else
            {
                _discord.Connect(_settings.DiscordClientId, _settings.DiscordClientSecret, _settings, userInitiated: true);
            }
        };
        PanelCall.DiscordMuteClicked += (_, _) => _discord.ToggleMute();
        PanelCall.DiscordDeafenClicked += (_, _) => _discord.ToggleDeafen();
        PanelCall.DiscordPttClicked += (_, _) => _discord.TogglePushToTalk();
        PanelCall.DiscordKrispClicked += (_, _) => _discord.ToggleNoiseSuppression();
        PanelCall.DiscordOutputVolumeDelta += (_, delta) => _discord.AdjustOutputVolume(delta);
        PanelCall.DiscordLeaveClicked += (_, _) => _discord.LeaveVoiceChannel();

        PanelChat.ToggleChatRequested += async (_, _) =>
        {
            if (_twitchChat.State is ChatConnectionState.Connected or ChatConnectionState.Connecting)
            {
                await _twitchChat.DisconnectAsync();
                RefreshChatPanel();
            }
            else if (TwitchChatService.IsValidChannelName(_settings.TwitchChannel))
            {
                _lastActiveChatChannel = TwitchChatService.NormalizeChannelName(_settings.TwitchChannel);
                await _twitchChat.ConnectAsync(_settings.TwitchChannel);
                RefreshChatPanel();
            }
            else
            {
                OpenSettingsWindow("Streaming");
            }
        };
        PanelChat.ClearRequested += (_, _) =>
        {
            _twitchChat.ClearMessages();
            RefreshChatPanel();
        };

        PanelSettings.Bind(_settings, _loc, ApplyExternalSettingsChange);
        PanelSettings.OpenFullSettingsRequested += (_, _) => OpenSettingsWindow();

        PanelAgents.RefreshRequested += (_, _) => _ = RefreshAgentsSnapshotAsync();
        PanelAgents.SettingsRequested += (_, _) => OpenSettingsWindow("AI agents");
        PanelAgents.FocusAgentWindowRequested += (_, hwnd) => FocusWindowHandle(hwnd);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        ApplyCaptureVisibility();

        AddClipboardFormatListener(_hwnd);
        RegisterHotKey(_hwnd, HOTKEY_ID_TOGGLE, MOD_CONTROL | MOD_ALT, (uint)'N');
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        GotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is System.Windows.Controls.TextBox)
            {
                _hoverCloseTimer.Stop();
                SetActivationAllowed(true);
            }
        };
        LostKeyboardFocus += (_, _) =>
        {
            if (!IsEditingTextInput())
            {
                SetActivationAllowed(false);
            }
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d &&
                (FindVisualParent<System.Windows.Controls.TextBox>(d) is not null ||
                 FindVisualParent<System.Windows.Controls.PasswordBox>(d) is not null))
            {
                SetActivationAllowed(true);
                if (_hwnd != IntPtr.Zero) SetForegroundWindow(_hwnd);
            }
        };
    }

    private void SetActivationAllowed(bool allow)
    {
        if (_hwnd == IntPtr.Zero) return;
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        int updated = allow
            ? (exStyle & ~WS_EX_NOACTIVATE)
            : (exStyle | WS_EX_NOACTIVATE);
        if (updated != exStyle)
        {
            SetWindowLong(_hwnd, GWL_EXSTYLE, updated);
        }
    }

    private static bool IsEditingTextInput() =>
        Keyboard.FocusedElement is System.Windows.Controls.TextBox or System.Windows.Controls.PasswordBox;

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match) return match;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HOTKEY_ID_TOGGLE);
            RemoveClipboardFormatListener(_hwnd);
        }

        StopSpringLoop();
        _tickTimer.Stop();
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _hudHideTimer.Stop();

        CloseCompanionWindows();
        _settingsWindow?.Close();
        _downloads.Dispose();
        _metrics.Dispose();
        _audioMeter.Dispose();
        _deck.Dispose();
        _obs.Dispose();
        _recorder.Dispose();
        _twitchChat.Dispose();
        _discord.Dispose();
        _media.Dispose();

        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID_TOGGLE)
        {
            ToggleExpanded();
            handled = true;
        }
        else if (msg == WM_CLIPBOARDUPDATE && _settings.ClipboardEnabled)
        {
            ScheduleClipboardCapture();
        }
        return IntPtr.Zero;
    }

    private void ApplyThemeAndFontTokens()
    {
        var appRes = System.Windows.Application.Current.Resources;
        string fontKey = (_settings.Font ?? "geist").ToLowerInvariant() switch
        {
            "inter" => "InterFont",
            "manrope" => "ManropeFont",
            "notosans" => "NotoSansFont",
            "nunito" => "NunitoFont",
            "roboto" => "RobotoFont",
            "quicksand" => "QuicksandFont",
            _ => "GeistFont"
        };
        if (appRes[fontKey] is FontFamily chosenFont)
        {
            appRes["ActiveUiFont"] = chosenFont;
        }

        string timeFontKey = (_settings.TimeFont ?? "mono").ToLowerInvariant() switch
        {
            "ui" => fontKey,
            "pixel" => "GeistPixelFont",
            "geist" => "GeistFont",
            "inter" => "InterFont",
            "manrope" => "ManropeFont",
            "notosans" => "NotoSansFont",
            "nunito" => "NunitoFont",
            "roboto" => "RobotoFont",
            "quicksand" => "QuicksandFont",
            _ => "GeistMonoFont"
        };
        if (appRes[timeFontKey] is FontFamily chosenTimeFont)
        {
            appRes["ActiveTimeFont"] = chosenTimeFont;
        }

        string accentKey = (_settings.Accent ?? "green").ToLowerInvariant() switch
        {
            "blue" => "AccentBlueBrush",
            "white" => "AccentWhiteBrush",
            "purple" => "AccentPurpleBrush",
            "pink" => "AccentPinkBrush",
            "orange" => "AccentOrangeBrush",
            "teal" => "AccentTealBrush",
            _ => "AccentGreenBrush"
        };
        if (appRes[accentKey] is Brush chosenAccent)
        {
            appRes["ActiveAccentBrush"] = chosenAccent;
        }

        string surfaceKey = (_settings.Surface ?? "black").ToLowerInvariant();
        if (surfaceKey == "glass")
        {
            int blur = Math.Clamp(_settings.GlassBlur, 10, 95);
            byte alpha = (byte)Math.Clamp((int)Math.Round(130 + (100 - blur) * 1.1), 130, 235);
            var glass = new SolidColorBrush(Color.FromArgb(alpha, 18, 18, 22));
            glass.Freeze();
            var glassBorder = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255));
            glassBorder.Freeze();
            IslandShell.Background = glass;
            IslandShell.BorderBrush = glassBorder;

            appRes["CardSurfaceBrush"] = CreateFrozenBrush(Color.FromArgb(148, 28, 28, 36));
            appRes["TileSurfaceBrush"] = CreateFrozenBrush(Color.FromArgb(156, 30, 30, 38));
            appRes["TileHoverBrush"] = CreateFrozenBrush(Color.FromArgb(196, 44, 44, 56));
            appRes["PillBgBrush"] = CreateFrozenBrush(Color.FromArgb(175, 36, 36, 46));
            appRes["PillHoverBrush"] = CreateFrozenBrush(Color.FromArgb(210, 50, 50, 64));
        }
        else if (surfaceKey == "graphite")
        {
            IslandShell.Background = (Brush)System.Windows.Application.Current.FindResource("IslandGraphiteBrush");
            IslandShell.BorderBrush = (Brush)System.Windows.Application.Current.FindResource("IslandBorderBrush");

            appRes["CardSurfaceBrush"] = CreateFrozenBrush(Color.FromRgb(34, 34, 42));
            appRes["TileSurfaceBrush"] = CreateFrozenBrush(Color.FromRgb(36, 36, 44));
            appRes["TileHoverBrush"] = CreateFrozenBrush(Color.FromRgb(48, 48, 58));
            appRes["PillBgBrush"] = CreateFrozenBrush(Color.FromRgb(42, 42, 52));
            appRes["PillHoverBrush"] = CreateFrozenBrush(Color.FromRgb(56, 56, 68));
        }
        else
        {
            IslandShell.Background = (Brush)System.Windows.Application.Current.FindResource("IslandSurfaceBrush");
            IslandShell.BorderBrush = (Brush)System.Windows.Application.Current.FindResource("IslandBorderBrush");

            appRes["CardSurfaceBrush"] = CreateFrozenBrush(Color.FromRgb(22, 22, 26));
            appRes["TileSurfaceBrush"] = CreateFrozenBrush(Color.FromRgb(23, 23, 27));
            appRes["TileHoverBrush"] = CreateFrozenBrush(Color.FromRgb(32, 32, 38));
            appRes["PillBgBrush"] = CreateFrozenBrush(Color.FromRgb(30, 30, 36));
            appRes["PillHoverBrush"] = CreateFrozenBrush(Color.FromRgb(42, 42, 50));
        }

        double roundFactor = Math.Clamp(_settings.CornerRoundness, 0, 100) / 100.0;
        appRes["RadiusCard"] = new CornerRadius(Math.Max(6.0, 16.0 * roundFactor));
        appRes["RadiusTile"] = new CornerRadius(Math.Max(6.0, 14.0 * roundFactor));
        appRes["RadiusPill"] = new CornerRadius(Math.Max(6.0, 16.0 * roundFactor));
        appRes["RadiusTab"] = new CornerRadius(Math.Max(4.0, 8.0 * roundFactor));

        _hoverOpenTimer?.Stop();
        if (_hoverOpenTimer is not null)
        {
            _hoverOpenTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.HoverDelayMs, 50, 1000));
        }

        SmoothReveal.ReduceMotion = EffectiveReduceMotion;
        ApplyCaptureVisibility();
        ApplyMorphTargets(snap: _isInitializingUi || EffectiveReduceMotion);
    }

    private void ApplyCaptureVisibility()
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            SetWindowDisplayAffinity(_hwnd, _settings.HideFromCaptures ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }
        catch { }
    }

    private void ApplyLocalizedChrome()
    {
        TabBtnMedia.ToolTip = _loc.T("Nothing playing");
        TabBtnWeb.ToolTip = _loc.T("Web");
        UpdateNotificationsBadge();
        TabBtnAgents.ToolTip = _loc.T("AI agents");
        TabBtnShelf.ToolTip = _loc.T("Shelf");
        TabBtnClipboard.ToolTip = _loc.T("Clipboard history");
        TabBtnWidgets.ToolTip = _loc.T("Widgets");
        TabBtnControls.ToolTip = _loc.T("Controls");
        TabBtnLauncher.ToolTip = _loc.T("Apps and shortcuts");
        TabBtnDeck.ToolTip = _loc.T("PC Deck");
        TabBtnCall.ToolTip = _loc.T("Calls");
        TabBtnChat.ToolTip = _loc.T("Chat");
        TabBtnSettings.ToolTip = _loc.T("Settings");

        TabBtnWeb.Visibility = _settings.WebPanel ? Visibility.Visible : Visibility.Collapsed;
        TabBtnShelf.Visibility = _settings.ShelfEnabled ? Visibility.Visible : Visibility.Collapsed;
        TabBtnClipboard.Visibility = _settings.ClipboardEnabled ? Visibility.Visible : Visibility.Collapsed;
        TabBtnControls.Visibility = _settings.ControlsPanel ? Visibility.Visible : Visibility.Collapsed;
        TabBtnLauncher.Visibility = _settings.LauncherPanel ? Visibility.Visible : Visibility.Collapsed;
        TabBtnDeck.Visibility = _settings.DeckPanel ? Visibility.Visible : Visibility.Collapsed;
        TabBtnCall.Visibility = _settings.ShowCallActivity ? Visibility.Visible : Visibility.Collapsed;
        TabBtnChat.Visibility = _settings.ChatEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private Brush GetAccentBrush() => (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");

    private void ApplyMorphTargets(bool snap = false)
    {
        bool isNotch = string.Equals(_settings.Shape, "Notch", StringComparison.OrdinalIgnoreCase);

        HaloOuter.RenderTransformOrigin = _settings.Position switch
        {
            nameof(IslandPosition.Left) => new System.Windows.Point(0, 0),
            nameof(IslandPosition.Right) => new System.Windows.Point(1, 0),
            _ => new System.Windows.Point(0.5, 0)
        };
        HaloOuter.Padding = isNotch ? new Thickness(4, 0, 4, 4) : new Thickness(4);
        HaloInner.Padding = isNotch ? new Thickness(3, 0, 3, 3) : new Thickness(3);
        IslandShell.BorderThickness = isNotch ? new Thickness(1, 0, 1, 1) : new Thickness(1);

        double targetExpand = _isExpanded ? 1.0 : 0.0;
        double targetHud = (!_isExpanded && _isHudActive) ? 1.0 : 0.0;
        double targetSlim = (!_isExpanded && !_isHudActive && _isSlim) ? 1.0 : 0.0;
        double targetBreath = (!_isExpanded && !_isHudActive && IsMouseOver && !EffectiveReduceMotion) ? 1.0 : 0.0;
        double targetOpacity = (_settings.HiddenUntilHover && !_isExpanded && !_isHudActive && !IsMouseOver) ? 0.06 : 1.0;
        double targetAmbient = (_isExpanded && _activePanel == CardPanel.Media && _mediaAlbumBmp is not null) ? 1.0 : 0.0;

        if (snap || EffectiveReduceMotion)
        {
            _expandMorphSpring.Snap(targetExpand);
            _hudMorphSpring.Snap(targetHud);
            _slimMorphSpring.Snap(targetSlim);
            _hoverBreathSpring.Snap(targetBreath);
            _shellOpacitySpring.Snap(targetOpacity);
            _ambientOpacitySpring.Snap(targetAmbient);
            RenderMorphState();
        }
        else
        {
            _expandMorphSpring.Target = targetExpand;
            _hudMorphSpring.Target = targetHud;
            _slimMorphSpring.Target = targetSlim;
            _hoverBreathSpring.Target = targetBreath;
            _shellOpacitySpring.Target = targetOpacity;
            _ambientOpacitySpring.Target = targetAmbient;
            EnsureRenderLoop();
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private void RenderMorphState()
    {
        double e = Math.Clamp(_expandMorphSpring.Value, 0.0, 1.0);
        double u = Math.Clamp(_hudMorphSpring.Value, 0.0, 1.0);
        double m = Math.Clamp(_slimMorphSpring.Value, 0.0, 1.0);
        double b = Math.Max(0.0, _hoverBreathSpring.Value);

        double hudTargetW = _isHudNotification ? MotionSpec.NotifyHudWidth : MotionSpec.HudWidth;
        double hudTargetH = _isHudNotification ? MotionSpec.NotifyHudHeight : MotionSpec.HudHeight;
        double hudTargetR = _isHudNotification ? MotionSpec.NotifyHudCornerRadius : MotionSpec.CompactCornerRadius;

        double baseW = Lerp(Lerp(_compactWidthSpring.Value, MotionSpec.SlimWidth, m), hudTargetW, u);
        double baseH = Lerp(Lerp(MotionSpec.CompactHeight, MotionSpec.SlimHeight, m), hudTargetH, u);
        double baseR = Lerp(Lerp(MotionSpec.CompactCornerRadius, MotionSpec.SlimCornerRadius, m), hudTargetR, u);

        double w = Lerp(baseW, MotionSpec.ExpandedWidth, e);
        double h = Lerp(baseH, MotionSpec.ExpandedHeight, e);
        double roundnessFactor = Math.Clamp(_settings.CornerRoundness, 0, 100) / 100.0;
        double r = Lerp(baseR, MotionSpec.ExpandedCornerRadius, e) * roundnessFactor;

        bool isNotch = string.Equals(_settings.Shape, "Notch", StringComparison.OrdinalIgnoreCase);
        IslandShell.Width = Math.Max(8.0, w);
        IslandShell.Height = Math.Max(6.0, h);
        ApplyShellCornerRadii(r, isNotch);

        double compactScale = Math.Clamp(_settings.Size, 75, 150) / 100.0;
        double expandedScale = Math.Clamp(_settings.OpenSize, 75, 150) / 100.0;
        double scale = Lerp(compactScale, expandedScale, e) * (1.0 + 0.026 * b);
        IslandScaleTransform.ScaleX = scale;
        IslandScaleTransform.ScaleY = scale;
        HaloOuter.Opacity = Math.Clamp(_shellOpacitySpring.Value, 0.0, 1.0);

        // Continuous overlapping crossfade between Compact / Expanded / HUD / Slim (zero black frame!)
        double compactOp = Math.Clamp(1.0 - e / 0.48, 0.0, 1.0)
                         * Math.Clamp(1.0 - u / 0.45, 0.0, 1.0)
                         * Math.Clamp(1.0 - m / 0.55, 0.0, 1.0);
        CompactView.Opacity = compactOp;
        CompactView.Visibility = compactOp > 0.008 ? Visibility.Visible : Visibility.Hidden;
        CompactView.IsHitTestVisible = compactOp > 0.4 && !_isExpanded && !_isHudActive && !_isSlim;
        double cs = 0.90 + 0.10 * compactOp;
        CompactViewScale.ScaleX = cs;
        CompactViewScale.ScaleY = cs;

        double expOp = Math.Clamp((e - 0.08) / 0.68, 0.0, 1.0);
        ExpandedView.Opacity = expOp;
        ExpandedView.Visibility = (expOp > 0.005 || e > 0.005) ? Visibility.Visible : Visibility.Hidden;
        ExpandedView.IsHitTestVisible = _isExpanded && expOp > 0.35;
        double es = 0.94 + 0.06 * Math.Clamp(e / 0.85, 0.0, 1.0);
        ExpandedViewScale.ScaleX = es;
        ExpandedViewScale.ScaleY = es;

        double hudOp = Math.Clamp((u - 0.10) / 0.65, 0.0, 1.0) * Math.Clamp(1.0 - e / 0.35, 0.0, 1.0);
        HudView.Opacity = hudOp;
        HudView.Visibility = hudOp > 0.008 ? Visibility.Visible : Visibility.Hidden;
        bool hudActiveHit = _isHudActive && hudOp > 0.35;
        HudView.IsHitTestVisible = hudActiveHit;
        HudNotifyView.IsHitTestVisible = hudActiveHit && _isHudNotification;
        HudStandardView.IsHitTestVisible = hudActiveHit && !_isHudNotification;
        double hs = 0.94 + 0.06 * hudOp;
        HudViewScale.ScaleX = hs;
        HudViewScale.ScaleY = hs;
        HudViewTranslate.Y = (1.0 - hudOp) * -4.0;

        double slimOp = Math.Clamp((m - 0.15) / 0.70, 0.0, 1.0) * Math.Clamp(1.0 - u / 0.35, 0.0, 1.0) * Math.Clamp(1.0 - e / 0.25, 0.0, 1.0);
        SlimStripView.Opacity = slimOp;
        SlimStripView.Visibility = slimOp > 0.008 ? Visibility.Visible : Visibility.Hidden;
        SlimStripView.IsHitTestVisible = _isSlim && slimOp > 0.4 && !_isExpanded;

        double clipW = Math.Max(0, w - 2.0);
        double clipH = Math.Max(0, h - (isNotch ? 1.0 : 2.0));
        double clipR = Math.Max(0, r - 1.0);

        double hudTintOp = _isHudNotification ? hudOp : 0.0;
        HudNotifyTintBackdrop.Opacity = hudTintOp;
        bool showHudTint = hudTintOp > 0.006;
        HudNotifyTintBackdrop.Visibility = showHudTint ? Visibility.Visible : Visibility.Hidden;
        if (showHudTint)
        {
            UpdateElementRoundedClip(HudNotifyTintBackdrop, clipW, clipH, clipR, isNotch);
        }

        double ambOp = Math.Clamp(_ambientOpacitySpring.Value, 0.0, 1.0) * Math.Clamp((e - 0.05) / 0.65, 0.0, 1.0);
        IslandAmbientBackdrop.Opacity = ambOp;
        bool showAmb = ambOp > 0.006 && IslandAmbientArtImg.Source is not null;
        IslandAmbientBackdrop.Visibility = showAmb ? Visibility.Visible : Visibility.Hidden;
        if (showAmb)
        {
            UpdateElementRoundedClip(IslandAmbientBackdrop, clipW, clipH, clipR, isNotch);
        }
    }

    private static void UpdateElementRoundedClip(FrameworkElement target, double width, double height, double radius, bool isNotch)
    {
        if (width <= 1 || height <= 1) return;
        double rx = Math.Min(radius, width / 2.0);
        double ry = Math.Min(radius, height / 2.0);

        if (!isNotch)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, width, height), rx, ry);
            clip.Freeze();
            target.Clip = clip;
            return;
        }

        double rad = Math.Min(rx, ry);
        var fig = new PathFigure { StartPoint = new System.Windows.Point(0, 0), IsClosed = true };
        fig.Segments.Add(new LineSegment(new System.Windows.Point(width, 0), false));
        fig.Segments.Add(new LineSegment(new System.Windows.Point(width, Math.Max(0, height - rad)), false));
        if (rad > 0.5)
        {
            fig.Segments.Add(new ArcSegment(new System.Windows.Point(Math.Max(0, width - rad), height), new System.Windows.Size(rad, rad), 0, false, SweepDirection.Clockwise, false));
            fig.Segments.Add(new LineSegment(new System.Windows.Point(rad, height), false));
            fig.Segments.Add(new ArcSegment(new System.Windows.Point(0, Math.Max(0, height - rad)), new System.Windows.Size(rad, rad), 0, false, SweepDirection.Clockwise, false));
        }
        else
        {
            fig.Segments.Add(new LineSegment(new System.Windows.Point(width, height), false));
            fig.Segments.Add(new LineSegment(new System.Windows.Point(0, height), false));
        }
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        target.Clip = geo;
    }

    private void ApplyShellCornerRadii(double r, bool isNotch)
    {
        double clampedR = Math.Max(0, r);
        IslandShell.CornerRadius = isNotch ? new CornerRadius(0, 0, clampedR, clampedR) : new CornerRadius(clampedR);
        HaloInner.CornerRadius = isNotch ? new CornerRadius(0, 0, clampedR + 3, clampedR + 3) : new CornerRadius(clampedR + 3);
        HaloOuter.CornerRadius = isNotch ? new CornerRadius(0, 0, clampedR + 6, clampedR + 6) : new CornerRadius(clampedR + 6);
    }

    private string ResolveHudIconKey(HudKind kind, string label, string value) => kind switch
    {
        HudKind.Volume => string.Equals(label, _loc.T("Muted"), StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(value, _loc.T("Muted"), StringComparison.OrdinalIgnoreCase)
            ? "Lucide_VolumeX"
            : "Lucide_Volume2",
        HudKind.Brightness => "Lucide_Sun",
        HudKind.MicMuted => "Lucide_MicOff",
        HudKind.MicLive => "Lucide_Mic",
        HudKind.Copied => "Lucide_Clipboard",
        HudKind.TimerDone => "Lucide_Clock",
        HudKind.DownloadDone => "Lucide_Download",
        HudKind.Charging or HudKind.LowBattery or HudKind.Unplugged => "Lucide_Power",
        HudKind.DeviceConnected or HudKind.DeviceDisconnected => "Lucide_Headphones",
        HudKind.Welcome => "Lucide_Zap",
        HudKind.Notification when label.Contains("RAM", StringComparison.OrdinalIgnoreCase) => "Lucide_Zap",
        HudKind.Notification when label.Contains("OBS", StringComparison.OrdinalIgnoreCase) => "Lucide_Record",
        _ => "Lucide_Bell"
    };

    public void ShowHud(HudKind kind, string label, string value)
    {
        if (_isExpanded)
        {
            if (kind is HudKind.Notification or HudKind.DownloadDone or HudKind.TimerDone or HudKind.LowBattery or HudKind.Reminder)
            {
                ShowExpandedToast(kind, label, value);
                PulseNotificationTabBell();
            }
            return;
        }

        _isHudNotification = false;
        _activeNotificationPopupItem = null;
        HudNotifyView.Visibility = Visibility.Collapsed;
        HudStandardView.Visibility = Visibility.Visible;

        string iconKey = ResolveHudIconKey(kind, label, value);
        HudIconPath.Data = (Geometry)System.Windows.Application.Current.FindResource(iconKey);
        HudLabelText.Text = label;
        HudValueText.Text = value;

        int holdMs = kind is HudKind.Notification or HudKind.DownloadDone or HudKind.TimerDone or HudKind.LowBattery or HudKind.Reminder
            ? EffectiveNotifyDurationMs
            : MotionSpec.HudHoldMs;
        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(holdMs);

        _isHudActive = true;
        if (!EffectiveReduceMotion)
        {
            _hoverBreathSpring.Impulse(0.42);
            if (kind is HudKind.Notification or HudKind.DownloadDone or HudKind.TimerDone or HudKind.LowBattery or HudKind.Reminder)
            {
                TriggerBellSwingAnimation(HudIconRotate, HudIconScale);
            }
        }
        ApplyMorphTargets(snap: false);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    private void ShowNotificationHud(AppNotificationItem item, string previewText)
    {
        if (_isExpanded)
        {
            ShowNotificationExpandedToast(item, previewText);
            PulseNotificationTabBell();
            return;
        }

        var (iconBmp, palette) = NotificationsPanelView.ResolveNotificationVisualStyle(item);
        HudNotifyTintFill.Background = ShortcutVisualHelper.CreateOpaqueGradient(palette.Start, palette.Mid, palette.End);
        string displayApp = string.IsNullOrWhiteSpace(item.AppName) ? "Float Pixel" : item.AppName.Trim();
        string displayContent = string.IsNullOrWhiteSpace(previewText) ? displayApp : previewText.Trim();

        HudNotifyAppText.Text = displayApp;
        HudNotifyContentText.Text = displayContent;

        if (iconBmp is not null)
        {
            HudNotifyIconImg.Source = iconBmp;
            HudNotifyIconImg.Visibility = Visibility.Visible;
            HudNotifyVectorPath.Visibility = Visibility.Collapsed;
            HudNotifyMonogram.Visibility = Visibility.Collapsed;
            HudNotifyIconBg.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        }
        else if (palette.IconGeometry is not null)
        {
            HudNotifyVectorPath.Data = palette.IconGeometry;
            HudNotifyVectorPath.Visibility = Visibility.Visible;
            HudNotifyIconImg.Visibility = Visibility.Collapsed;
            HudNotifyMonogram.Visibility = Visibility.Collapsed;
            HudNotifyIconBg.Background = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            HudNotifyIconImg.Visibility = Visibility.Collapsed;
            HudNotifyVectorPath.Visibility = Visibility.Collapsed;
            HudNotifyMonogram.Text = displayApp[..1].ToUpperInvariant();
            HudNotifyMonogram.Visibility = Visibility.Visible;
            HudNotifyIconBg.Background = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
        }

        HudStandardView.Visibility = Visibility.Collapsed;
        HudNotifyView.Visibility = Visibility.Visible;

        _activeNotificationPopupItem = item;
        _isHudNotification = true;
        _isHudActive = true;
        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(EffectiveNotifyDurationMs);
        if (!EffectiveReduceMotion)
        {
            _hoverBreathSpring.Impulse(0.45);
            TriggerBellSwingAnimation(HudNotifyIconRotate, HudNotifyIconScale);
        }
        ApplyMorphTargets(snap: false);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    private void ShowExpandedToast(HudKind kind, string label, string value)
    {
        _activeNotificationPopupItem = null;
        ExpandedToastBanner.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
        ExpandedToastBanner.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        ExpandedToastIconImg.Visibility = Visibility.Collapsed;
        ExpandedToastIconPath.Visibility = Visibility.Visible;
        ExpandedToastIconPath.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, "ActiveAccentBrush");
        string iconKey = ResolveHudIconKey(kind, label, value);
        ExpandedToastIconPath.Data = (Geometry)System.Windows.Application.Current.FindResource(iconKey);
        ExpandedToastAppText.Text = label;
        ExpandedToastBodyText.Text = string.IsNullOrWhiteSpace(value) ? label : value;

        AnimateExpandedToastIn();
    }

    private void ShowNotificationExpandedToast(AppNotificationItem item, string previewText)
    {
        var (iconBmp, palette) = NotificationsPanelView.ResolveNotificationVisualStyle(item);
        ExpandedToastBanner.Background = ShortcutVisualHelper.CreateOpaqueGradient(palette.Start, palette.Mid, palette.End);
        ExpandedToastBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

        string displayApp = string.IsNullOrWhiteSpace(item.AppName) ? "Float Pixel" : item.AppName.Trim();
        ExpandedToastAppText.Text = displayApp;
        ExpandedToastBodyText.Text = string.IsNullOrWhiteSpace(previewText) ? displayApp : previewText.Trim();

        if (iconBmp is not null)
        {
            ExpandedToastIconImg.Source = iconBmp;
            ExpandedToastIconImg.Visibility = Visibility.Visible;
            ExpandedToastIconPath.Visibility = Visibility.Collapsed;
        }
        else if (palette.IconGeometry is not null)
        {
            ExpandedToastIconImg.Visibility = Visibility.Collapsed;
            ExpandedToastIconPath.Visibility = Visibility.Visible;
            ExpandedToastIconPath.Stroke = System.Windows.Media.Brushes.White;
            ExpandedToastIconPath.Data = palette.IconGeometry;
        }
        else
        {
            ExpandedToastIconImg.Visibility = Visibility.Collapsed;
            ExpandedToastIconPath.Visibility = Visibility.Visible;
            ExpandedToastIconPath.Stroke = System.Windows.Media.Brushes.White;
            ExpandedToastIconPath.Data = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Bell");
        }

        _activeNotificationPopupItem = item;
        AnimateExpandedToastIn();
    }

    private void AnimateExpandedToastIn()
    {
        _isExpandedToastVisible = true;
        ExpandedToastBanner.Visibility = Visibility.Visible;
        ExpandedToastBanner.IsHitTestVisible = true;

        _expandedToastHideTimer.Stop();
        _expandedToastHideTimer.Interval = TimeSpan.FromMilliseconds(EffectiveNotifyDurationMs);
        _expandedToastHideTimer.Start();

        if (EffectiveReduceMotion)
        {
            ExpandedToastBanner.BeginAnimation(OpacityProperty, null);
            ExpandedToastTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            ExpandedToastScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ExpandedToastScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ExpandedToastBanner.Opacity = 1.0;
            ExpandedToastTranslate.Y = 0.0;
            ExpandedToastScale.ScaleX = 1.0;
            ExpandedToastScale.ScaleY = 1.0;
            return;
        }

        var easeOut = new ExponentialEase { Exponent = 4.5, EasingMode = EasingMode.EaseOut };
        easeOut.Freeze();
        var opAnim = new DoubleAnimation(ExpandedToastBanner.Opacity, 1.0, TimeSpan.FromMilliseconds(185)) { EasingFunction = easeOut };
        var yAnim = new DoubleAnimation(-20.0, 0.0, TimeSpan.FromMilliseconds(250)) { EasingFunction = easeOut };
        var sxAnim = new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(250)) { EasingFunction = easeOut };
        var syAnim = new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(250)) { EasingFunction = easeOut };
        Timeline.SetDesiredFrameRate(opAnim, 120);
        Timeline.SetDesiredFrameRate(yAnim, 120);
        Timeline.SetDesiredFrameRate(sxAnim, 120);
        Timeline.SetDesiredFrameRate(syAnim, 120);
        ExpandedToastBanner.BeginAnimation(OpacityProperty, opAnim);
        ExpandedToastTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        ExpandedToastScale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
        ExpandedToastScale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);

        TriggerBellSwingAnimation(ExpandedToastIconRotate, null);
    }

    private void DismissExpandedToast(bool immediate = false)
    {
        _isExpandedToastVisible = false;
        _expandedToastHideTimer.Stop();
        ExpandedToastBanner.IsHitTestVisible = false;

        if (immediate || EffectiveReduceMotion)
        {
            ExpandedToastBanner.BeginAnimation(OpacityProperty, null);
            ExpandedToastTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            ExpandedToastScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ExpandedToastScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ExpandedToastBanner.Opacity = 0.0;
            ExpandedToastTranslate.Y = -20.0;
            ExpandedToastBanner.Visibility = Visibility.Collapsed;
            return;
        }

        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fadeOut = new DoubleAnimation(ExpandedToastBanner.Opacity, 0.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn };
        fadeOut.Completed += (_, _) =>
        {
            if (!_isExpandedToastVisible)
            {
                ExpandedToastBanner.Visibility = Visibility.Collapsed;
            }
        };
        ExpandedToastBanner.BeginAnimation(OpacityProperty, fadeOut);
        ExpandedToastTranslate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(ExpandedToastTranslate.Y, -16.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn });
    }

    private void ExpandedToastBanner_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var item = _activeNotificationPopupItem;
        _activeNotificationPopupItem = null;
        DismissExpandedToast();
        if (item is not null)
        {
            OpenNotificationApp(item);
        }
        else
        {
            OpenPanel(CardPanel.Notifications);
        }
    }

    private void HudNotifyView_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _hoverOpenTimer.Stop();
        var item = _activeNotificationPopupItem;
        _activeNotificationPopupItem = null;
        _isHudActive = false;
        _isHudNotification = false;
        _hudHideTimer.Stop();
        ApplyMorphTargets(snap: EffectiveReduceMotion);
        if (item is not null)
        {
            OpenNotificationApp(item);
        }
        else
        {
            OpenPanel(CardPanel.Notifications, expandIfCollapsed: true);
        }
    }

    private void PulseNotificationTabBell()
    {
        if (EffectiveReduceMotion) return;
        TriggerBellSwingAnimation(TabBellRotate, TabBellScale);

        var pulse = new DoubleAnimationUsingKeyFrames();
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
        NotificationsUnreadBadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse, HandoffBehavior.SnapshotAndReplace);
        NotificationsUnreadBadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse, HandoffBehavior.SnapshotAndReplace);
    }

    private static void TriggerBellSwingAnimation(RotateTransform rotate, ScaleTransform? scale)
    {
        var swing = new DoubleAnimationUsingKeyFrames();
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(-18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(-10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(440))));
        rotate.BeginAnimation(RotateTransform.AngleProperty, swing, HandoffBehavior.SnapshotAndReplace);

        if (scale is not null)
        {
            var pop = new DoubleAnimationUsingKeyFrames();
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.24, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(0.96, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250))));
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private int EffectiveNotifyMaxCount => Math.Clamp(_settings.NotifyMaxCount, 10, 100);
    private int EffectiveNotifyDurationMs => Math.Clamp(_settings.NotifyDurationMs, 1200, 6000);

    private void UpdateNotificationsBadge()
    {
        int unread = _notifications.UnreadCount;
        bool shouldShow = unread > 0;
        if (shouldShow != _isUnreadBadgeVisible)
        {
            _isUnreadBadgeVisible = shouldShow;
            if (shouldShow)
            {
                SmoothReveal.ShowAnimated(NotificationsUnreadBadge, 180, offsetY: 0, startScale: 0.55, allowHitTest: false);
            }
            else
            {
                SmoothReveal.HideAnimated(NotificationsUnreadBadge, 150, offsetY: 0, endScale: 0.55);
            }
        }
        TabBtnNotifications.ToolTip = unread > 0
            ? $"{_loc.T("Notifications")} ({unread})"
            : _loc.T("Notifications");
    }

    private void RaiseNotification(string appName, string title, string body, HudKind hudKind = HudKind.Notification, bool showHud = true, bool playSound = false, string? appAumid = null)
    {
        var item = _notifications.AddNotice(appName, title, body, EffectiveNotifyMaxCount, appAumid);
        PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
        if (_isExpanded && _activePanel == CardPanel.Notifications)
        {
            _notifications.MarkAllRead();
        }
        UpdateNotificationsBadge();

        if (playSound && _settings.NotifySound)
        {
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }

        if (showHud)
        {
            string hudValue = hudKind == HudKind.Notification
                ? (_settings.NotifyShowPreview
                    ? (!string.IsNullOrWhiteSpace(title) ? title : body)
                    : _loc.T("Preview hidden"))
                : body;
            if (hudKind == HudKind.Notification)
            {
                ShowNotificationHud(item, hudValue);
                if (!_isExpanded) PulseNotificationTabBell();
            }
            else
            {
                ShowHud(hudKind, appName, hudValue);
            }
        }
    }

    public void TriggerTestNotification()
    {
        RaiseNotification(
            "Float Pixel",
            _loc.T("Test notification"),
            _loc.T("New notifications appear in the island and stay in one list. They never leave this PC."),
            HudKind.Notification,
            showHud: true,
            playSound: true);
    }

    private void ScheduleClipboardCapture()
    {
        if (_isClipboardReadScheduled) return;
        _isClipboardReadScheduled = true;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await CaptureClipboardChangeAsync();
            }
            finally
            {
                _isClipboardReadScheduled = false;
            }
        }, System.Windows.Threading.DispatcherPriority.Normal);
    }

    private async Task CaptureClipboardChangeAsync()
    {
        int[] retryDelaysMs = [15, 45, 95, 180, 320];
        foreach (int delay in retryDelaysMs)
        {
            if (delay > 0) await Task.Delay(delay);

            try
            {
                if (TryCaptureClipboardOnce())
                {
                    _lastClipboardSequenceNumber = GetClipboardSequenceNumber();
                    return;
                }
            }
            catch (COMException)
            {
                // Transient OpenClipboard lock while source app still owns clipboard; retry after brief backoff.
            }
            catch (ExternalException)
            {
                // Same transient clipboard lock surfaced via ExternalException.
            }
            catch
            {
                // Try remaining attempts with fallback readers
            }
        }

        try
        {
            _lastClipboardSequenceNumber = GetClipboardSequenceNumber();
        }
        catch { }
    }

    private bool TryCaptureClipboardOnce()
    {
        if (System.Windows.Clipboard.ContainsData("PNG") &&
            System.Windows.Clipboard.GetData("PNG") is MemoryStream pngStream)
        {
            var pngBytes = pngStream.ToArray();
            if (pngBytes.Length > 0)
            {
                var bmpInfo = LoadBitmap(pngBytes);
                int w = bmpInfo?.PixelWidth ?? 0;
                int h = bmpInfo?.PixelHeight ?? 0;
                if (_clipboard.AddImage(pngBytes, w, h, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
                {
                    PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
                }
                return true;
            }
        }

        if (System.Windows.Clipboard.ContainsImage())
        {
            var bmp = System.Windows.Clipboard.GetImage();
            if (bmp is not null)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var ms = new MemoryStream();
                enc.Save(ms);
                if (_clipboard.AddImage(ms.ToArray(), bmp.PixelWidth, bmp.PixelHeight, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
                {
                    PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
                }
                return true;
            }
        }

        if (System.Windows.Forms.Clipboard.ContainsImage())
        {
            using var wfImg = System.Windows.Forms.Clipboard.GetImage();
            if (wfImg is not null)
            {
                using var ms = new MemoryStream();
                wfImg.Save(ms, ImageFormat.Png);
                if (_clipboard.AddImage(ms.ToArray(), wfImg.Width, wfImg.Height, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
                {
                    PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
                }
                return true;
            }
        }

        if (System.Windows.Clipboard.ContainsFileDropList())
        {
            var dropList = System.Windows.Clipboard.GetFileDropList();
            var files = dropList.Cast<string>().ToList();
            if (_clipboard.AddFiles(files, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
            {
                PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
            }
            return true;
        }

        if (System.Windows.Clipboard.ContainsText(System.Windows.TextDataFormat.UnicodeText) || System.Windows.Clipboard.ContainsText())
        {
            var text = System.Windows.Clipboard.ContainsText(System.Windows.TextDataFormat.UnicodeText)
                ? System.Windows.Clipboard.GetText(System.Windows.TextDataFormat.UnicodeText)
                : System.Windows.Clipboard.GetText();
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (_clipboard.AddText(text, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
                {
                    PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
                }
                return true;
            }
        }

        if (System.Windows.Forms.Clipboard.ContainsText())
        {
            var wfText = System.Windows.Forms.Clipboard.GetText();
            if (!string.IsNullOrWhiteSpace(wfText))
            {
                if (_clipboard.AddText(wfText, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
                {
                    PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
                }
                return true;
            }
        }

        return false;
    }

    public void RepositionIsland()
    {
        double maxScale = Math.Max(1.0, Math.Max(_settings.Size, _settings.OpenSize) / 100.0);
        Width = Math.Ceiling(MotionSpec.ExpandedWidth * maxScale + 48);
        Height = Math.Ceiling(MotionSpec.ExpandedHeight * maxScale + 48);

        if (_settings.AllMonitors && !_isExpanded)
        {
            try
            {
                _lastActiveScreen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            }
            catch { }
        }

        Rect area = SystemParameters.WorkArea;
        if (_settings.AllMonitors && _lastActiveScreen is { } targetScreen)
        {
            var wa = targetScreen.WorkingArea;
            var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var tl = transform.Transform(new System.Windows.Point(wa.Left, wa.Top));
            var br = transform.Transform(new System.Windows.Point(wa.Right, wa.Bottom));
            area = new Rect(tl, br);
        }
        bool isNotch = string.Equals(_settings.Shape, "Notch", StringComparison.OrdinalIgnoreCase);
        double gap = (_isSlim || isNotch) ? 0 : Math.Clamp(_settings.TopGapDip, 0, 36);

        HaloOuter.HorizontalAlignment = _settings.Position switch
        {
            nameof(IslandPosition.Left) => System.Windows.HorizontalAlignment.Left,
            nameof(IslandPosition.Right) => System.Windows.HorizontalAlignment.Right,
            _ => System.Windows.HorizontalAlignment.Center
        };

        Left = _settings.Position switch
        {
            nameof(IslandPosition.Left) => area.Left + 24,
            nameof(IslandPosition.Right) => area.Right - Width - 24,
            _ => area.Left + (area.Width - Width) / 2.0
        };
        Top = area.Top + gap;
    }

    public void ToggleIslandVisibility()
    {
        if (IsVisible && !_isHidingIsland)
        {
            _manuallyHidden = true;
            HideIslandSmooth();
        }
        else
        {
            _manuallyHidden = false;
            _hiddenByFullscreen = false;
            ShowIslandSmooth();
        }
    }

    private void ShowIslandSmooth()
    {
        _isHidingIsland = false;
        SmoothReveal.SnapVisible(HaloInner);
        Show();
        RepositionIsland();

        if (EffectiveReduceMotion)
        {
            ApplyMorphTargets(snap: true);
            return;
        }

        _shellOpacitySpring.Snap(0.0);
        ApplyMorphTargets(snap: false);
        SmoothReveal.Reveal(
            HaloInner,
            delayMs: 0,
            durationMs: 230,
            offsetY: -7.0,
            offsetX: 0.0,
            startScale: 0.93,
            origin: new System.Windows.Point(0.5, 0));
    }

    private void HideIslandSmooth()
    {
        if (EffectiveReduceMotion || !IsVisible)
        {
            _isHidingIsland = false;
            Hide();
            return;
        }

        _isHidingIsland = true;
        var easeIn = new ExponentialEase { Exponent = 3.5, EasingMode = EasingMode.EaseIn };
        easeIn.Freeze();
        var fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(145)) { EasingFunction = easeIn };
        Timeline.SetDesiredFrameRate(fade, 120);
        fade.Completed += (_, _) =>
        {
            if (!_isHidingIsland) return;
            _isHidingIsland = false;
            HaloInner.BeginAnimation(OpacityProperty, null);
            SmoothReveal.SnapVisible(HaloInner);
            Hide();
        };
        HaloInner.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    public void ToggleExpanded() => SetExpanded(!_isExpanded);

    public void SetExpanded(bool expand)
    {
        if (expand)
        {
            _isExpanded = true;
            _isSlim = false;
            _isHudActive = false;
            _hudHideTimer.Stop();

            if (_activePanel == CardPanel.Notifications)
            {
                PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
                _notifications.MarkAllRead();
                UpdateNotificationsBadge();
            }

            RepositionIsland();
            ApplyMorphTargets(snap: false);
            Dispatcher.InvokeAsync(() => UpdateSlidingTabTargetForPanel(_activePanel, snap: true),
                System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }

        _isExpanded = false;
        DismissExpandedToast(immediate: true);
        SetActivationAllowed(false);
        ApplyMorphTargets(snap: false);
    }

    private void ApplyCollapsedVisualState()
    {
        if (_isHudActive) return;
        ApplyMorphTargets(snap: _isInitializingUi);
        RepositionIsland();
    }

    private void EnsureRenderLoop()
    {
        if (!_isSpringActive)
        {
            _isSpringActive = true;
            _lastRenderTicks = Stopwatch.GetTimestamp();
            _lastRenderingTime = TimeSpan.MinValue;
            CompositionTarget.Rendering += OnSpringRenderFrame;
        }
    }

    private void StopSpringLoop()
    {
        if (_isSpringActive)
        {
            _isSpringActive = false;
            CompositionTarget.Rendering -= OnSpringRenderFrame;
        }
    }

    private void OnSpringRenderFrame(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs rea)
        {
            if (rea.RenderingTime == _lastRenderingTime) return;
            _lastRenderingTime = rea.RenderingTime;
        }

        long nowTicks = Stopwatch.GetTimestamp();
        double dt = _lastRenderTicks == 0 ? (1.0 / 60.0) : (double)(nowTicks - _lastRenderTicks) / Stopwatch.Frequency;
        _lastRenderTicks = nowTicks;
        dt = Math.Clamp(dt, 0.001, 0.05);

        bool reduce = _settings.ReduceMotion ?? false;
        string? motion = _settings.Motion;
        string? speed = _settings.AnimationSpeed;

        bool morphDirty = false;
        var morphSpec = SpringSpec.Scaled(SpringPresets.CapsuleMorph, motion, speed);

        if (!_expandMorphSpring.IsSettled(0.0008, 0.002))
        {
            _expandMorphSpring.Step(dt, morphSpec, 0.0008, 0.002);
            morphDirty = true;
        }
        if (!_hudMorphSpring.IsSettled(0.001, 0.003))
        {
            _hudMorphSpring.Step(dt, SpringSpec.Scaled(SpringPresets.HudMorph, motion, speed), 0.001, 0.003);
            morphDirty = true;
        }
        if (!_slimMorphSpring.IsSettled(0.001, 0.003))
        {
            _slimMorphSpring.Step(dt, morphSpec, 0.001, 0.003);
            morphDirty = true;
        }
        if (!_compactWidthSpring.IsSettled(0.25, 0.6))
        {
            _compactWidthSpring.Step(dt, SpringSpec.Scaled(SpringPresets.CompactResize, motion, speed), 0.25, 0.6);
            morphDirty = true;
        }
        if (!_hoverBreathSpring.IsSettled(0.001, 0.004))
        {
            _hoverBreathSpring.Step(dt, SpringSpec.Scaled(SpringPresets.HoverBreath, motion, speed), 0.001, 0.004);
            morphDirty = true;
        }
        if (!_shellOpacitySpring.IsSettled(0.004, 0.015))
        {
            _shellOpacitySpring.Step(dt, SpringPresets.OpacityGlide, 0.004, 0.015);
            morphDirty = true;
        }
        if (!_ambientOpacitySpring.IsSettled(0.005, 0.015))
        {
            _ambientOpacitySpring.Step(dt, SpringPresets.Fade, 0.005, 0.015);
            morphDirty = true;
        }

        if (morphDirty)
        {
            RenderMorphState();
        }

        if (!_tabProgressSpring.IsSettled(0.004, 0.012))
        {
            double t = Math.Clamp(_tabProgressSpring.Step(dt, SpringSpec.Scaled(SpringPresets.TabProgress, motion, speed), 0.004, 0.012), 0.0, 1.0);
            ApplyTabTransitionFrame(t);

            if (_tabProgressSpring.IsSettled(0.004, 0.012))
            {
                FinishTabTransition();
            }
        }

        if (!_tabDotXSpring.IsSettled(0.12, 0.3))
        {
            double x = _tabDotXSpring.Step(dt, SpringSpec.Scaled(SpringPresets.TabIndicator, motion, speed));
            ApplySlidingTabIndicatorPosition(x, _tabDotXSpring.Velocity);
            if (_tabDotXSpring.IsSettled(0.12, 0.3))
            {
                SlidingTabStretch.ScaleX = 1.0;
            }
        }

        if (_showVisualizer && !reduce)
        {
            AnimateVisualizerGpuFrame(dt);
        }

        bool springsSettled =
            _expandMorphSpring.IsSettled(0.0008, 0.002) &&
            _compactWidthSpring.IsSettled(0.25, 0.6) &&
            _hudMorphSpring.IsSettled(0.001, 0.003) &&
            _slimMorphSpring.IsSettled(0.001, 0.003) &&
            _hoverBreathSpring.IsSettled(0.001, 0.004) &&
            _shellOpacitySpring.IsSettled(0.004, 0.015) &&
            _ambientOpacitySpring.IsSettled(0.005, 0.015) &&
            _tabProgressSpring.IsSettled(0.004, 0.012) &&
            _tabDotXSpring.IsSettled(0.12, 0.3);

        if (springsSettled && (!_showVisualizer || reduce))
        {
            RenderMorphState();
            StopSpringLoop();
        }
    }

    private (TranslateTransform Slide, ScaleTransform Scale) EnsurePanelTransform(UIElement view)
    {
        if (_panelTransforms.TryGetValue(view, out var existing))
        {
            return existing;
        }

        var slide = new TranslateTransform(0, 0);
        var scale = new ScaleTransform(1, 1);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(slide);
        view.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        view.RenderTransform = group;
        var entry = (slide, scale);
        _panelTransforms[view] = entry;
        return entry;
    }

    private void ApplyTabTransitionFrame(double t)
    {
        const double travelDip = 44.0;
        if (_outgoingTabView is not null)
        {
            var (outSlide, outScale) = EnsurePanelTransform(_outgoingTabView);
            outSlide.X = -_tabSlideDir * travelDip * t;
            double s = 1.0 - 0.03 * t;
            outScale.ScaleX = s;
            outScale.ScaleY = s;
            _outgoingTabView.Opacity = Math.Clamp(1.0 - t * 1.45, 0.0, 1.0);
        }

        if (_incomingTabView is not null)
        {
            var (inSlide, inScale) = EnsurePanelTransform(_incomingTabView);
            inSlide.X = _tabSlideDir * travelDip * (1.0 - t);
            double s = 0.97 + 0.03 * t;
            inScale.ScaleX = s;
            inScale.ScaleY = s;
            _incomingTabView.Opacity = Math.Clamp((t - 0.10) / 0.90, 0.0, 1.0);
        }
    }

    private void FinishTabTransition()
    {
        if (_outgoingTabView is not null && !ReferenceEquals(_outgoingTabView, _incomingTabView))
        {
            _outgoingTabView.Visibility = Visibility.Hidden;
            _outgoingTabView.IsHitTestVisible = false;
            _outgoingTabView.Opacity = 0.0;
            var (outSlide, outScale) = EnsurePanelTransform(_outgoingTabView);
            outSlide.X = 0;
            outScale.ScaleX = 1.0;
            outScale.ScaleY = 1.0;
        }
        _outgoingTabView = null;

        if (_incomingTabView is not null)
        {
            var (inSlide, inScale) = EnsurePanelTransform(_incomingTabView);
            inSlide.X = 0;
            inScale.ScaleX = 1.0;
            inScale.ScaleY = 1.0;
            _incomingTabView.Opacity = 1.0;
            _incomingTabView.IsHitTestVisible = true;
        }
    }

    private void ApplySlidingTabIndicatorPosition(double x, double velocity = 0.0)
    {
        SlidingTabTransform.X = x;
        SlidingTabHighlightTransform.X = x - (SlidingTabHighlight.Width - SlidingTabPill.Width) / 2.0;
        SlidingTabStretch.ScaleX = 1.0 + Math.Min(0.65, Math.Abs(velocity) / 900.0);
    }

    public void OpenPanel(CardPanel panel, bool expandIfCollapsed = true)
    {
        var map = new (CardPanel Panel, UIElement View, System.Windows.Controls.Button TabBtn, Border Dot)[]
        {
            (CardPanel.Media, PanelMedia, TabBtnMedia, DotMedia),
            (CardPanel.Web, PanelWeb, TabBtnWeb, DotWeb),
            (CardPanel.Notifications, PanelNotifications, TabBtnNotifications, DotNotifications),
            (CardPanel.Agents, PanelAgents, TabBtnAgents, DotAgents),
            (CardPanel.Shelf, PanelShelf, TabBtnShelf, DotShelf),
            (CardPanel.Clipboard, PanelClipboard, TabBtnClipboard, DotClipboard),
            (CardPanel.Widgets, PanelWidgets, TabBtnWidgets, DotWidgets),
            (CardPanel.Controls, PanelControls, TabBtnControls, DotControls),
            (CardPanel.Launcher, PanelLauncher, TabBtnLauncher, DotLauncher),
            (CardPanel.Deck, PanelDeck, TabBtnDeck, DotDeck),
            (CardPanel.Call, PanelCall, TabBtnCall, DotCall),
            (CardPanel.Chat, PanelChat, TabBtnChat, DotChat),
            (CardPanel.Settings, PanelSettings, TabBtnSettings, DotSettings)
        };

        int nextIdx = Array.FindIndex(map, x => x.Panel == panel);
        if (nextIdx < 0)
        {
            nextIdx = 0;
            panel = CardPanel.Media;
        }

        UIElement? previousView = _lastTabIndex >= 0 && _lastTabIndex < map.Length ? map[_lastTabIndex].View : null;
        int direction = nextIdx >= _lastTabIndex ? 1 : -1;
        bool tabChanged = nextIdx != _lastTabIndex && previousView is not null;
        _lastTabIndex = nextIdx;
        _activePanel = panel;

        System.Windows.Controls.Button activeBtn = map[nextIdx].TabBtn;
        UIElement nextView = map[nextIdx].View;
        var accent = GetAccentBrush();
        SlidingTabPill.Background = accent;

        foreach (var entry in map)
        {
            bool isSelected = entry.Panel == panel;
            entry.Dot.Visibility = Visibility.Collapsed;
            entry.TabBtn.Opacity = isSelected ? 1.0 : 0.62;
            SetTabButtonActiveIcon(entry.TabBtn, isSelected);
            if (!ReferenceEquals(entry.View, nextView) && !ReferenceEquals(entry.View, previousView))
            {
                entry.View.Visibility = Visibility.Hidden;
                entry.View.IsHitTestVisible = false;
                entry.View.Opacity = 0.0;
                if (_panelTransforms.TryGetValue(entry.View, out var tr))
                {
                    tr.Slide.X = 0;
                    tr.Scale.ScaleX = 1.0;
                    tr.Scale.ScaleY = 1.0;
                }
            }
        }

        if (_outgoingTabView is not null && !ReferenceEquals(_outgoingTabView, previousView) && !ReferenceEquals(_outgoingTabView, nextView))
        {
            _outgoingTabView.Visibility = Visibility.Hidden;
            _outgoingTabView.IsHitTestVisible = false;
            _outgoingTabView.Opacity = 0.0;
        }

        UpdateSlidingTabTarget(activeBtn, snap: !_hasSlidingTabInit);

        nextView.Visibility = Visibility.Visible;
        nextView.IsHitTestVisible = true;
        _incomingTabView = nextView;

        if (_isExpanded && tabChanged && !EffectiveReduceMotion)
        {
            _tabSlideDir = direction;
            _outgoingTabView = previousView;
            if (_outgoingTabView is not null)
            {
                _outgoingTabView.Visibility = Visibility.Visible;
                _outgoingTabView.IsHitTestVisible = false;
            }
            _tabProgressSpring.Snap(0.0);
            _tabProgressSpring.Target = 1.0;
            ApplyTabTransitionFrame(0.0);

            // Subtle capsule breathing impulse when flipping between tabs
            _hoverBreathSpring.Impulse(0.28);
            EnsureRenderLoop();
        }
        else
        {
            _outgoingTabView = previousView;
            _tabProgressSpring.Snap(1.0);
            FinishTabTransition();
        }

        if (panel == CardPanel.Notifications && (expandIfCollapsed || _isExpanded))
        {
            PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
            _notifications.MarkAllRead();
            UpdateNotificationsBadge();
        }
        if (panel == CardPanel.Agents)
        {
            _ = RefreshAgentsSnapshotAsync();
        }
        if (panel == CardPanel.Clipboard)
        {
            if (_settings.ClipboardEnabled && !_isClipboardReadScheduled)
            {
                uint seq = GetClipboardSequenceNumber();
                if (seq != 0 && seq != _lastClipboardSequenceNumber)
                {
                    ScheduleClipboardCapture();
                }
            }
            PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        }

        _settings.LastPanel = panel.ToString();
        if (!_isInitializingUi) SettingsStore.Save(_settings);
        if (_isExpanded)
        {
            double targetAmbient = (_activePanel == CardPanel.Media && _mediaAlbumBmp is not null)
                ? (_isMusicPlaying ? 1.0 : 0.52)
                : 0.0;
            if (EffectiveReduceMotion)
            {
                _ambientOpacitySpring.Snap(targetAmbient);
                RenderMorphState();
            }
            else
            {
                _ambientOpacitySpring.Target = targetAmbient;
                EnsureRenderLoop();
            }
        }
        if (expandIfCollapsed && !_isExpanded) SetExpanded(true);
    }

    private async Task RefreshAgentsSnapshotAsync()
    {
        if (_isAgentScanRunning) return;
        _isAgentScanRunning = true;
        try
        {
            var items = await Task.Run(() => _agents.PollActiveAgents());
            _latestAgents = items;
            PanelAgents.Refresh(items, _loc);
        }
        catch { }
        finally
        {
            _isAgentScanRunning = false;
        }
    }

    private void OnAgentWebhookReceived(string source, string name, string body)
    {
        if (!_settings.AgentsEnabled) return;
        if (_agents.IngestWebhookPayload(source, name, body, _settings.CustomAgents))
        {
            _ = RefreshAgentsSnapshotAsync();
        }
    }

    private void OnNotificationWebhookReceived(string app, string title, string body, string aumid)
    {
        string safeApp = string.IsNullOrWhiteSpace(app) ? "Float Pixel" : app.Trim();
        string safeTitle = string.IsNullOrWhiteSpace(title)
            ? (string.IsNullOrWhiteSpace(body) ? safeApp : body.Trim())
            : title.Trim();
        string safeBody = string.IsNullOrWhiteSpace(body) ? safeTitle : body.Trim();
        RaiseNotification(
            safeApp,
            safeTitle,
            safeBody,
            HudKind.Notification,
            showHud: true,
            playSound: _settings.NotifySound,
            appAumid: string.IsNullOrWhiteSpace(aumid) ? null : aumid.Trim());
    }

    private static void FocusWindowHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, 9); // SW_RESTORE
            }
            SetForegroundWindow(hwnd);
        }
        catch { }
    }

    private void UpdateSlidingTabTargetForPanel(CardPanel panel, bool snap)
    {
        var btn = panel switch
        {
            CardPanel.Web => TabBtnWeb,
            CardPanel.Notifications => TabBtnNotifications,
            CardPanel.Agents => TabBtnAgents,
            CardPanel.Shelf => TabBtnShelf,
            CardPanel.Clipboard => TabBtnClipboard,
            CardPanel.Widgets => TabBtnWidgets,
            CardPanel.Controls => TabBtnControls,
            CardPanel.Launcher => TabBtnLauncher,
            CardPanel.Deck => TabBtnDeck,
            CardPanel.Call => TabBtnCall,
            CardPanel.Chat => TabBtnChat,
            CardPanel.Settings => TabBtnSettings,
            _ => TabBtnMedia
        };
        UpdateSlidingTabTarget(btn, snap);
    }

    private void UpdateSlidingTabTarget(System.Windows.Controls.Button btn, bool snap)
    {
        try
        {
            if (TabHeaderGrid.ActualWidth <= 0 || btn.Visibility != Visibility.Visible) return;
            var pos = btn.TransformToAncestor(TabHeaderGrid).Transform(new System.Windows.Point(btn.ActualWidth / 2.0, 0));
            double targetX = pos.X - (SlidingTabPill.Width / 2.0);
            if (snap || !_hasSlidingTabInit || EffectiveReduceMotion)
            {
                _hasSlidingTabInit = true;
                _tabDotXSpring.Snap(targetX);
                ApplySlidingTabIndicatorPosition(targetX, 0.0);
            }
            else
            {
                _tabDotXSpring.Target = targetX;
                EnsureRenderLoop();
            }
        }
        catch { }
    }

    private static CardPanel ParsePanel(string? name)
    {
        if (string.Equals(name, "Apps", StringComparison.OrdinalIgnoreCase)) return CardPanel.Launcher;
        if (string.Equals(name, "Calls", StringComparison.OrdinalIgnoreCase)) return CardPanel.Call;
        return Enum.TryParse<CardPanel>(name, ignoreCase: true, out var parsed) ? parsed : CardPanel.Media;
    }

    private async Task OnTickAsync()
    {
        if (_isTickRunning) return;
        _isTickRunning = true;
        try
        {
            _tickCounter++;
            var now = DateTime.Now;
            UpdateCompactClockDisplay(now);

            if (_settings.ClipboardEnabled && !_isClipboardReadScheduled)
            {
                uint seq = GetClipboardSequenceNumber();
                if (seq != 0 && seq != _lastClipboardSequenceNumber)
                {
                    ScheduleClipboardCapture();
                }
            }

            if (_settings.AllMonitors && !_isExpanded && (_tickCounter % 2 == 0))
            {
                RepositionIsland();
            }

            if (_settings.HiddenUntilHover && !_isExpanded && !_isHudActive && !IsMouseOver)
            {
                _shellOpacitySpring.Target = 0.06;
                EnsureRenderLoop();
            }

            var targetBounds = GetCurrentScreenBounds();
            if (_settings.HideInFullscreen && !_manuallyHidden)
            {
                bool isFs = _windowEnumerator.IsForegroundFullscreen(targetBounds);
                if (isFs && IsVisible)
                {
                    _hiddenByFullscreen = true;
                    _isHidingIsland = false;
                    Hide();
                }
                else if (!isFs && _hiddenByFullscreen)
                {
                    _hiddenByFullscreen = false;
                    ShowIslandSmooth();
                }
            }
            else if (_hiddenByFullscreen && !_manuallyHidden)
            {
                _hiddenByFullscreen = false;
                ShowIslandSmooth();
            }

            if (!_isExpanded && _settings.SlimWhenCovered)
            {
                bool covered = IsTopCenterCoveredByForegroundWindow();
                if (covered != _isSlim)
                {
                    _isSlim = covered;
                    SetExpanded(false);
                }
            }

            if (_focusRunning)
            {
                if (_focusRemainingSeconds > 0) _focusRemainingSeconds--;
                PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, _focusRunning);
                if (_focusRemainingSeconds == 0)
                {
                    if (!_isBreakPhase && _settings.BreakMinutes > 0)
                    {
                        _isBreakPhase = true;
                        _focusRemainingSeconds = Math.Max(1, _settings.BreakMinutes) * 60;
                        PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, true);
                        var msg = _loc.T("Focus done, take a break");
                        RaiseNotification("Float Pixel", _loc.T("Focus timer"), msg, HudKind.TimerDone, showHud: true, playSound: true);
                    }
                    else
                    {
                        _isBreakPhase = false;
                        _focusRunning = false;
                        PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, false);
                        var msg = _loc.T("Break over");
                        RaiseNotification("Float Pixel", _loc.T("Focus timer"), msg, HudKind.TimerDone, showHud: true, playSound: true);
                    }
                }
            }

            var bgTelemetry = await Task.Run(() =>
            {
                var sampled = _metrics.Sample();
                PrivacySensorState priv = default;
                if (_settings.PrivacyIndicator) _privacy.Poll(out priv);
                _downloads.IsEnabled = _settings.WatchDownloads;
                var dl = _settings.WatchDownloads ? _downloads.Poll() : null;
                return (sampled, priv, dl);
            });
            var snap = bgTelemetry.sampled;
            var privacyState = bgTelemetry.priv;
            var activeDownload = bgTelemetry.dl;
            _lastMetricsSnap = snap;
            _lastActiveDownload = activeDownload;
            _hasActiveDownload = activeDownload is not null;

            var netText = $"D {FormatRate(snap.DownloadBytesPerSec)}    U {FormatRate(snap.UploadBytesPerSec)}";
            PanelWidgets.UpdateMetrics(snap, netText);
            PanelWidgets.UpdateClockAndCountdown(
                now,
                _settings.TimeFormat,
                loc: _loc,
                showAmPm: _settings.ShowAmPm,
                showSeconds: _settings.ShowSeconds,
                dateFormat: _settings.DateFormat);

            MemoryTrimmer.TrimIfDue(180);

            if (_settings.ShowLockKeysHud)
            {
                foreach (var lk in _inputEvents.PollLockKeys())
                {
                    ShowHud(HudKind.Notification, lk.KeyName, lk.IsActive ? "ON" : "OFF");
                }
            }

            if (_settings.ShowBatteryHud)
            {
                var (chargingChanged, lowTriggered) = _inputEvents.PollBatteryEvents(snap.BatteryPercent, snap.IsCharging);
                if (chargingChanged.HasValue && snap.BatteryPercent.HasValue)
                {
                    string est = _settings.BatteryEstimate && !chargingChanged.Value && snap.BatteryRemainingSeconds.HasValue
                        ? $" · {TimeSpan.FromSeconds(snap.BatteryRemainingSeconds.Value):h\\hmm}"
                        : string.Empty;
                    ShowHud(
                        chargingChanged.Value ? HudKind.Charging : HudKind.Unplugged,
                        _loc.T(chargingChanged.Value ? "Charging" : "On battery"),
                        $"{snap.BatteryPercent.Value}%{est}");
                }
                else if (lowTriggered && snap.BatteryPercent.HasValue)
                {
                    string val = $"{snap.BatteryPercent.Value}%";
                    RaiseNotification("Power", _loc.T("Low battery"), val, HudKind.LowBattery, showHud: true, playSound: false);
                }
            }

            if (_settings.PrivacyIndicator && privacyState.AnyActive)
            {
                PrivacyDot.Fill = privacyState.CameraActive ? CameraPrivacyBrush : MicPrivacyBrush;
                PrivacyDot.ToolTip = string.IsNullOrWhiteSpace(privacyState.ActiveAppName)
                    ? _loc.T(privacyState.CameraActive ? "Camera active" : "Microphone active")
                    : $"{_loc.T(privacyState.CameraActive ? "Camera" : "Mic")}: {privacyState.ActiveAppName}";
                SetPrivacyDotVisible(true);
            }
            else
            {
                SetPrivacyDotVisible(false);
            }

            if (_gamerStrip is { IsVisible: true })
            {
                double fps = _settings.OverlayFps ? snap.CompositorFps : 0.0;
                double frametime = _settings.OverlayFrametime ? snap.CompositorFrametimeMs : 0.0;
                _gamerStrip.UpdateFromSnapshot(snap, fps, frametime, now);
            }

            var media = await _media.GetCurrentAsync();
            await ApplyMediaSnapshotAsync(media, now, activeDownload, snap);

            if (_customTaskbar is { IsVisible: true })
            {
                var openWindows = _windowEnumerator.EnumerateWindows();
                var windowTuples = openWindows.Select(w => (w.Hwnd, w.Title)).ToList();
                var activeHwnd = openWindows.FirstOrDefault(w => w.IsForeground)?.Hwnd ?? IntPtr.Zero;
                _customTaskbar.UpdateWindows(windowTuples, activeHwnd);
                _customTaskbar.UpdateNowPlaying(media.Title, media.Artist, media.IsPlaying, _mediaAlbumBmp);
                _customTaskbar.UpdateFocusTimer(_focusRemainingSeconds, _focusRunning);
                _customTaskbar.UpdateClock(
                    now,
                    _settings.TimeFormat,
                    showAmPm: _settings.ShowAmPm,
                    showSeconds: _settings.ShowSeconds,
                    dateFormat: _settings.DateFormat);
            }

            if (_settings.MirrorNotifications && (_tickCounter % 3 == 0))
            {
                var osItems = await _notifications.PollOsNotificationsAsync(EffectiveNotifyMaxCount);
                if (osItems.Count > 0)
                {
                    PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
                    if (_isExpanded && _activePanel == CardPanel.Notifications)
                    {
                        _notifications.MarkAllRead();
                    }
                    UpdateNotificationsBadge();
                    if (_settings.NotifySound)
                    {
                        try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                    }
                    var first = osItems[0];
                    string hudVal = _settings.NotifyShowPreview
                        ? (!string.IsNullOrWhiteSpace(first.Body) && string.Equals(first.Title, first.AppName, StringComparison.Ordinal)
                            ? first.Body
                            : first.Title)
                        : _loc.T("Preview hidden");
                    ShowNotificationHud(first, hudVal);
                    if (!_isExpanded) PulseNotificationTabBell();
                }
            }

            if (_settings.AgentsEnabled && !_isAgentScanRunning &&
                ((_isExpanded && _activePanel == CardPanel.Agents) || (_tickCounter % 2 == 0)))
            {
                _isAgentScanRunning = true;
                _ = Task.Run(() =>
                {
                    var active = _agents.PollAgents(out var completed);
                    return (active, completed);
                }).ContinueWith(t =>
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        _isAgentScanRunning = false;
                        if (t.IsCompletedSuccessfully)
                        {
                            var (active, completed) = t.Result;
                            _latestAgents = active;
                            if (_isExpanded && _activePanel == CardPanel.Agents)
                            {
                                PanelAgents.Refresh(active, _loc);
                            }
                            if (_settings.AgentsNotifyDone && completed.Count > 0)
                            {
                                string agentName = completed[0];
                                RaiseNotification(agentName, _loc.T("AI agents"), _loc.T("Done"), HudKind.Notification, showHud: true, playSound: true);
                            }
                        }
                    });
                });
            }

            if (_isExpanded)
            {
                if (_activePanel is CardPanel.Controls or CardPanel.Call or CardPanel.Media)
                {
                    await RefreshControlsAsync(showVolumeHudOnChange: true);
                }
                if (_activePanel == CardPanel.Launcher)
                {
                    PanelLauncher.UpdateRecordingState(_recorder.IsRecording || (_lastObsStatus?.IsRecording ?? false), _recorder.Elapsed, _loc);
                }
                if (_activePanel == CardPanel.Widgets)
                {
                    _lastWeather = await _weather.GetWeatherAsync(_settings.WeatherLatitude, _settings.WeatherLongitude, _settings.WeatherFahrenheit);
                    PanelWidgets.UpdateWeather(_lastWeather);
                }
            }
            else if (_settings.ShowVolumeHud)
            {
                await RefreshControlsAsync(showVolumeHudOnChange: true);
            }
        }
        finally
        {
            _isTickRunning = false;
        }
    }

    private string BuildCompactIdleText(DateTime now, SystemMetricsSnapshot? snap)
    {
        if (_recorder.IsRecording)
        {
            var e = _recorder.Elapsed;
            return $"REC {(int)e.TotalMinutes:D2}:{e.Seconds:D2}";
        }

        if (_focusRunning)
        {
            return FormatTimer(_focusRemainingSeconds);
        }

        if (_settings.AgentsEnabled && _latestAgents?.FirstOrDefault(a => a.State is AgentState.Waiting or AgentState.Working) is { } liveAgent)
        {
            return $"{liveAgent.Name} · {(!string.IsNullOrWhiteSpace(liveAgent.CurrentAction) ? liveAgent.CurrentAction : _loc.T(liveAgent.Status))}";
        }

        return (_settings.IdleShows ?? "empty").ToLowerInvariant() switch
        {
            "clock" => _settings.CompactShowDate && _settings.ShowCompactClock
                ? now.ToString("dddd", CultureInfo.CurrentCulture)
                : ClockFormatter.FormatDate(now, _settings, CultureInfo.CurrentCulture),
            "weather" => _lastWeather is not null
                ? $"{_lastWeather.Temp}{_lastWeather.UnitSymbol} · {_loc.T(_lastWeather.Condition)}"
                : _loc.T("Weather"),
            "stats" => snap is not null ? $"CPU {snap.CpuPercent:F0}% · RAM {snap.RamPercent:F0}%" : _loc.T("Stats"),
            "battery" => snap?.BatteryPercent.HasValue == true
                ? (snap.IsCharging ? $"{snap.BatteryPercent.Value}% · {_loc.T("Charging")}" : $"{snap.BatteryPercent.Value}%")
                : _loc.T("Battery"),
            _ => string.IsNullOrWhiteSpace(_settings.IdleText) ? "Float Pixel" : _settings.IdleText.Trim()
        };
    }

    private void UpdateCompactClockDisplay(DateTime now)
    {
        if (!_settings.ShowCompactClock)
        {
            CompactRightText.Text = string.Empty;
            if (CompactRightText.Visibility == Visibility.Visible)
            {
                SmoothReveal.HideAnimated(CompactRightText, 140, offsetY: 0, endScale: 0.9);
            }
            return;
        }

        CompactRightText.Text = ClockFormatter.FormatCompactRight(now, _settings, CultureInfo.CurrentCulture);
        if (CompactRightText.Visibility != Visibility.Visible)
        {
            SmoothReveal.ShowAnimated(CompactRightText, 180, offsetY: 0, startScale: 0.9, allowHitTest: false);
        }
    }

    private void UpdateCompactDesiredWidth()
    {
        try
        {
            CompactView.Measure(new System.Windows.Size(440, 26));
            double desired = Math.Clamp(Math.Ceiling(CompactView.DesiredSize.Width) + 22.0, MotionSpec.CompactWidth, 432.0);
            if (_isInitializingUi || EffectiveReduceMotion)
            {
                _compactWidthSpring.Snap(desired);
                RenderMorphState();
            }
            else if (Math.Abs(_compactWidthSpring.Target - desired) > 1.0)
            {
                _compactWidthSpring.Target = desired;
                EnsureRenderLoop();
            }
        }
        catch { }
    }

    private async Task RefreshControlsAsync(bool showVolumeHudOnChange = false)
    {
        var c = await _controls.ReadSnapshotAsync();
        ApplyControlSnapshot(c, showVolumeHudOnChange);
    }

    private void ApplyControlSnapshot(SystemControlSnapshot c, bool showVolumeHudOnChange = false)
    {
        if (showVolumeHudOnChange &&
            _settings.ShowVolumeHud &&
            _lastObservedVolume.HasValue &&
            (_lastObservedVolume.Value != c.VolumePercent || _lastObservedMute != c.IsMuted))
        {
            ShowHud(
                HudKind.Volume,
                c.IsMuted ? _loc.T("Muted") : _loc.T("Volume"),
                c.IsMuted ? _loc.T("Muted") : $"{c.VolumePercent}%");
        }

        _lastObservedVolume = c.VolumePercent;
        _lastObservedMute = c.IsMuted;

        PanelMedia.UpdateVolume(c.VolumePercent);
        PanelMedia.SetMuted(c.IsMuted);
        PanelControls.ApplySnapshot(c, _focusRunning, _loc);
        PanelCall.ApplySnapshot(c, _loc);
        PanelCall.ApplyDiscordSnapshot(_discord.GetSnapshot(), _loc);
    }

    private void OnDiscordStateChanged(DiscordStateSnapshot discord)
    {
        PanelCall.ApplyDiscordSnapshot(discord, _loc);
        _settingsWindow?.RefreshDiscordUi();
    }

    private static void SetTabButtonActiveIcon(System.Windows.Controls.Button btn, bool active)
    {
        var brushKey = active ? "TextPrimaryBrush" : "IconMutedBrush";
        if (System.Windows.Application.Current.TryFindResource(brushKey) is not Brush brush) return;

        if (btn.Content is System.Windows.Shapes.Path directPath)
        {
            if (directPath.Fill is not null) directPath.Fill = brush;
            else directPath.Stroke = brush;
        }
        else if (btn.Content is System.Windows.Controls.Panel panelHost)
        {
            foreach (var child in panelHost.Children)
            {
                if (child is System.Windows.Shapes.Path nestedPath)
                {
                    if (nestedPath.Fill is not null) nestedPath.Fill = brush;
                    else nestedPath.Stroke = brush;
                    break;
                }
            }
        }
    }

    private async Task SyncObsConnectionAsync()
    {
        if (_settings.ObsEnabled)
        {
            if (!_obs.IsConnected || _obs.ConnectedPort != _settings.ObsPort)
            {
                bool ok = await _obs.ConnectAsync(_settings.ObsPort);
                if (ok)
                {
                    _lastObsStatus = await _obs.GetRecordStatusAsync();
                }
            }
        }
        else if (_obs.IsConnected)
        {
            await _obs.DisconnectAsync();
            _lastObsStatus = null;
        }
    }

    private void OnObsRecordStatusChanged(ObsRecordStatus status)
    {
        bool? wasRecording = _lastObsStatus?.IsRecording;
        _lastObsStatus = status;

        if (wasRecording.HasValue && wasRecording.Value != status.IsRecording)
        {
            ShowHud(
                HudKind.Notification,
                _loc.T(status.IsRecording ? "OBS: start recording" : "OBS: stop recording"),
                status.Timecode);
        }
    }

    public async Task<string> ConnectObsAndReportAsync()
    {
        bool ok = await _obs.ConnectAsync(_settings.ObsPort);
        if (ok)
        {
            _lastObsStatus = await _obs.GetRecordStatusAsync();
            return _loc.T("Found OBS on this PC: port {0}, password read from OBS. Nothing to set up.", _settings.ObsPort);
        }
        return _obs.LastError ?? _loc.T("OBS Studio is not installed on this PC.");
    }

    public async Task TriggerObsFromTrayAsync()
    {
        if (!_obs.IsConnected)
        {
            if (!_settings.ObsEnabled)
            {
                _settings.ObsEnabled = true;
                SettingsStore.Save(_settings);
            }
            bool connected = await _obs.ConnectAsync(_settings.ObsPort);
            if (!connected)
            {
                OpenSettingsWindow("Streaming");
                return;
            }
        }

        var status = await _obs.ToggleRecordAsync();
        _lastObsStatus = status;
        ShowHud(
            HudKind.Notification,
            _loc.T(status.IsRecording ? "OBS: start recording" : "OBS: stop recording"),
            status.Timecode);
    }

    private async Task SyncChatConnectionAsync()
    {
        string normalized = TwitchChatService.NormalizeChannelName(_settings.TwitchChannel);
        if (_settings.ChatEnabled && TwitchChatService.IsValidChannelName(normalized))
        {
            if (_twitchChat.State == ChatConnectionState.Disconnected ||
                !string.Equals(_lastActiveChatChannel, normalized, StringComparison.OrdinalIgnoreCase))
            {
                _lastActiveChatChannel = normalized;
                await _twitchChat.ConnectAsync(normalized);
            }
        }
        else if (_twitchChat.State != ChatConnectionState.Disconnected)
        {
            _lastActiveChatChannel = null;
            await _twitchChat.DisconnectAsync();
        }
        RefreshChatPanel();
    }

    private void OnTwitchChatMessage(TwitchChatMessage msg)
    {
        PanelChat.AppendMessage(new ChatMessageItem(msg.Author, msg.ColorHex, msg.Text));
    }

    private void RefreshChatPanel()
    {
        bool hasChannel = TwitchChatService.IsValidChannelName(_settings.TwitchChannel);
        bool isConnected = _twitchChat.State == ChatConnectionState.Connected;
        bool isRunning = _twitchChat.State is ChatConnectionState.Connected or ChatConnectionState.Connecting;
        string statusText = _twitchChat.State switch
        {
            ChatConnectionState.Connected => $"#{_twitchChat.CurrentChannel}",
            ChatConnectionState.Connecting => _loc.T("Connecting to chat…"),
            ChatConnectionState.Error => _twitchChat.LastError ?? _loc.T("Twitch cannot be reached."),
            _ => _loc.T("Chat overlay is stopped.")
        };

        var items = _twitchChat.Messages
            .Select(m => new ChatMessageItem(m.Author, m.ColorHex, m.Text))
            .ToList();

        PanelChat.Refresh(items, statusText, isConnected, isRunning, _loc, hasChannel);
    }

    private void SyncCompanionWindows()
    {
        bool glassSurface = string.Equals(_settings.Surface, "glass", StringComparison.OrdinalIgnoreCase);

        if (_settings.GamerOverlay)
        {
            _gamerStrip ??= new GamerStripWindow();
            _gamerStrip.Configure(
                _settings.StripPosition,
                _settings.StripOpacity,
                _settings.OverlayFps,
                _settings.OverlayFrametime,
                _settings.OverlayCpu,
                _settings.OverlayGpu,
                _settings.OverlayRam,
                _settings.OverlayNetwork,
                _settings.OverlayUpload,
                _settings.OverlayClock,
                _settings.NetworkInBits,
                _settings.TimeFormat,
                glassSurface);
            _gamerStrip.SetHideFromCaptures(_settings.HideFromCaptures);
            if (!_gamerStrip.IsVisible)
            {
                _gamerStrip.Show();
                _gamerStrip.Reposition();
            }
        }
        else if (_gamerStrip is not null)
        {
            _gamerStrip.CloseSmooth();
            _gamerStrip = null;
        }

        if (_settings.TaskbarEnabled)
        {
            if (_customTaskbar is null)
            {
                _customTaskbar = new CustomTaskbarWindow();
                _customTaskbar.WindowClicked += (_, hwnd) => _windowEnumerator.ActivateWindow(hwnd);
                _customTaskbar.WindowCloseRequested += (_, hwnd) => _windowEnumerator.CloseWindow(hwnd);
                _customTaskbar.MediaClicked += (_, _) => { Show(); OpenPanel(CardPanel.Media); };
                _customTaskbar.FocusTimerClicked += (_, _) => { Show(); OpenPanel(CardPanel.Widgets); };
                _customTaskbar.SettingsClicked += (_, _) => OpenSettingsWindow();
            }
            _customTaskbar.Configure(_settings.TaskbarAutoHide, _settings.TaskbarShowTray, glassSurface, _settings.TimeFormat);
            _customTaskbar.ApplyLocalization(_loc);
            if (!_customTaskbar.IsVisible)
            {
                _customTaskbar.Show();
                _customTaskbar.Reposition();
            }
        }
        else if (_customTaskbar is not null)
        {
            _customTaskbar.Close();
            _customTaskbar = null;
        }

        if (_settings.WallpaperEnabled &&
            !string.IsNullOrWhiteSpace(_settings.WallpaperPath) &&
            File.Exists(_settings.WallpaperPath))
        {
            if (_liveWallpaper is null)
            {
                _liveWallpaper = new LiveWallpaperWindow();
                _liveWallpaper.MediaFailed += (_, err) => Dispatcher.Invoke(() =>
                {
                    RaiseNotification("Float Pixel", _loc.T("Wallpaper"), err, HudKind.Notification, showHud: false, playSound: false);
                });
            }
            _liveWallpaper.Configure(_settings.WallpaperPath, _settings.WallpaperVolume, _settings.WallpaperDim);
            if (!_liveWallpaper.IsVisible)
            {
                _liveWallpaper.Show();
                _liveWallpaper.AttachToDesktop();
            }
            _liveWallpaper.Resume();
        }
        else if (_liveWallpaper is not null)
        {
            _liveWallpaper.Stop();
            _liveWallpaper.Close();
            _liveWallpaper.Dispose();
            _liveWallpaper = null;
        }
    }

    private void CloseCompanionWindows()
    {
        if (_gamerStrip is not null)
        {
            _gamerStrip.Close();
            _gamerStrip = null;
        }
        if (_customTaskbar is not null)
        {
            _customTaskbar.Close();
            _customTaskbar = null;
        }
        if (_liveWallpaper is not null)
        {
            _liveWallpaper.Stop();
            _liveWallpaper.Close();
            _liveWallpaper.Dispose();
            _liveWallpaper = null;
        }
    }

    public bool IsRunAtStartupEnabled() => _startup.IsEnabled();

    public void SetRunAtStartup(bool enabled)
    {
        _startup.SetEnabled(enabled);
        _settings.RunAtStartup = _startup.IsEnabled();
        SettingsStore.Save(_settings);
    }

    public void ToggleFocusTimerFromTray() => ToggleFocusTimer();

    public void ApplyExternalSettingsChange()
    {
        SettingsStore.Save(_settings);
        _clipboard.SyncSnippets(_settings);
        ApplyThemeAndFontTokens();
        ApplyLocalizedChrome();
        UpdateCompactClockDisplay(DateTime.Now);
        UpdateCompactDesiredWidth();
        RepositionIsland();
        PanelWidgets.BuildCalendar(GetAccentBrush(), _loc);
        PanelWidgets.ApplyWidgetOptions(_settings, _loc);
        PanelWidgets.UpdateClockAndCountdown(
            DateTime.Now,
            _settings.TimeFormat,
            loc: _loc,
            showAmPm: _settings.ShowAmPm,
            showSeconds: _settings.ShowSeconds,
            dateFormat: _settings.DateFormat);
        PanelWidgets.SetNoteText(_settings.NoteText);
        PanelWeb.Bind(_settings, _loc, () => SettingsStore.Save(_settings));
        PanelLauncher.BindSlots(_settings, _loc, () => SettingsStore.Save(_settings));
        PanelShelf.Refresh(_shelf.Items, _loc);
        PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
        _notifications.TrimToMaxCount(EffectiveNotifyMaxCount);
        PanelNotifications.Refresh(_notifications.Items, _loc, _settings.NotifyShowPreview);
        UpdateNotificationsBadge();
        PanelDeck.UpdateState(_deck.IsRunning, _deck.EndpointUrl, _settings.NotifyPort, bindFailed: false, _loc);
        _downloads.IsEnabled = _settings.WatchDownloads;
        if (!_settings.PrivacyIndicator) SetPrivacyDotVisible(false);
        if (_isExpanded)
        {
            Dispatcher.InvokeAsync(() => UpdateSlidingTabTargetForPanel(_activePanel, snap: false),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }
        SyncCompanionWindows();
        _ = SyncObsConnectionAsync();
        _ = SyncChatConnectionAsync();
    }

    private ScreenBounds GetCurrentScreenBounds()
    {
        try
        {
            var pt = new System.Drawing.Point((int)Math.Round(Left + Width / 2.0), (int)Math.Round(Top + 10));
            var screen = System.Windows.Forms.Screen.FromPoint(pt);
            var b = screen.Bounds;
            return new ScreenBounds(b.Left, b.Top, b.Width, b.Height);
        }
        catch
        {
            var b = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
            return new ScreenBounds(b.Left, b.Top, b.Width, b.Height);
        }
    }

    private void ToggleFocusTimer()
    {
        if (!_focusRunning && _focusRemainingSeconds <= 0)
        {
            _isBreakPhase = false;
            _focusRemainingSeconds = Math.Max(1, _settings.FocusMinutes) * 60;
        }
        _focusRunning = !_focusRunning;
        PanelWidgets.UpdateTimer(_focusRemainingSeconds, _settings.FocusMinutes, _settings.BreakMinutes, _focusRunning);
        _ = RefreshControlsAsync();
    }

    private async Task CaptureScreenshotAsync()
    {
        if (_isExpanded)
        {
            SetExpanded(false);
            await Task.Delay(210);
        }
        var sb = GetCurrentScreenBounds();
        var bounds = new Rectangle(sb.Left, sb.Top, sb.Width, sb.Height);
        using var bmp = new Bitmap(bounds.Width, bounds.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
        }
        var dir = Path.Combine(SettingsStore.AppDataDirectory, "captures");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"Screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        bmp.Save(path, ImageFormat.Png);
        if (_settings.CapturesToShelf)
        {
            _shelf.AddPaths([path]);
            PanelShelf.Refresh(_shelf.Items, _loc);
            OpenPanel(CardPanel.Shelf);
        }
        else
        {
            ShowHud(HudKind.Notification, _loc.T("Screenshot"), Path.GetFileName(path));
        }
    }

    private async Task CaptureRegionSnipAsync()
    {
        if (_isExpanded)
        {
            SetExpanded(false);
            await Task.Delay(220);
        }

        var sb = GetCurrentScreenBounds();
        var bounds = new Rectangle(sb.Left, sb.Top, sb.Width, sb.Height);
        using var frozen = new Bitmap(bounds.Width, bounds.Height);
        using (var g = Graphics.FromImage(frozen))
        {
            g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
        }

        var overlay = new SnipOverlayWindow(
            frozen,
            bounds,
            _loc.T("Drag to snip area  ·  Esc or Right-click to cancel"));

        if (overlay.ShowDialog() == true && overlay.CapturedRegion is { } cropped && overlay.CapturedSource is { } imgSrc)
        {
            using (cropped)
            {
                try
                {
                    System.Windows.Clipboard.SetImage(imgSrc);
                }
                catch { }

                var dir = Path.Combine(SettingsStore.AppDataDirectory, "captures");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"Snip_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                cropped.Save(path, ImageFormat.Png);
                if (_settings.CapturesToShelf)
                {
                    _shelf.AddPaths([path]);
                    PanelShelf.Refresh(_shelf.Items, _loc);
                }
                ShowHud(HudKind.Copied, _loc.T("Snip"), _loc.T("Copied & saved"));
            }
        }
    }

    public async Task ToggleRecordActionAsync()
    {
        if (_recorder.IsRecording)
        {
            var (ok, filePath, duration) = await _recorder.StopRecordingAsync();
            PanelLauncher.UpdateRecordingState(false, TimeSpan.Zero, _loc);
            UpdateCompactVisualState();
            if (ok && !string.IsNullOrWhiteSpace(filePath))
            {
                if (_settings.CapturesToShelf)
                {
                    _shelf.AddPaths([filePath]);
                    PanelShelf.Refresh(_shelf.Items, _loc);
                }
                ShowHud(
                    HudKind.Notification,
                    _loc.T("Recording saved"),
                    $"{(int)duration.TotalMinutes:D2}:{duration.Seconds:D2}");
            }
            else
            {
                ShowHud(HudKind.Notification, _loc.T("Record"), _recorder.LastError ?? _loc.T("Stopped"));
            }
            return;
        }

        if (_obs.IsConnected || (_settings.ObsEnabled && Process.GetProcessesByName("obs64").Length > 0))
        {
            await TriggerObsFromTrayAsync();
            return;
        }

        var bounds = GetCurrentScreenBounds();
        var rect = new Rectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        if (_recorder.StartRecording(rect))
        {
            PanelLauncher.UpdateRecordingState(true, TimeSpan.Zero, _loc);
            if (_isExpanded) SetExpanded(false);
            ShowHud(HudKind.Notification, _loc.T("Recording started"), "REC 00:00");
            UpdateCompactVisualState();
            return;
        }

        if (_settings.ObsEnabled)
        {
            await TriggerObsFromTrayAsync();
            return;
        }

        ShowHud(HudKind.Notification, _loc.T("Record"), _recorder.LastError ?? _loc.T("Recorder unavailable"));
    }

    private void UpdateCompactVisualState()
    {
        if (!_isExpanded && !_isHudActive)
        {
            SetCompactCenterText(BuildCompactIdleText(DateTime.Now, _lastMetricsSnap), _recorder.IsRecording ? "rec" : $"idle:{_settings.IdleShows}");
            UpdateCompactDesiredWidth();
        }
    }

    private void ToggleDeck()
    {
        bool bindFailed = false;
        if (_deck.IsRunning) _deck.Stop();
        else if (!_deck.Start(_settings.NotifyPort)) bindFailed = true;

        PanelDeck.UpdateState(_deck.IsRunning, _deck.EndpointUrl, _settings.NotifyPort, bindFailed, _loc);
    }

    private bool IsTopCenterCoveredByForegroundWindow()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _hwnd) return false;
            if (!GetWindowRect(fg, out var r)) return false;
            var b = GetCurrentScreenBounds();
            double midX = b.Left + b.Width / 2.0;
            return r.Top <= b.Top + 16 && r.Left < midX && r.Right > midX && (r.Right - r.Left) > 700;
        }
        catch { return false; }
    }

    private void AnimateVisualizerGpuFrame(double dtSeconds)
    {
        double clampedDt = Math.Clamp(dtSeconds, 0.001, 0.05);
        _vizPhaseRad += clampedDt * 2.35;
        if (_vizPhaseRad > Math.PI * 200.0) _vizPhaseRad -= Math.PI * 200.0;

        var accent = GetAccentBrush();
        if (!ReferenceEquals(accent, _lastVizBrush))
        {
            _lastVizBrush = accent;
            for (int i = 0; i < _vizBars.Length; i++)
            {
                _vizBars[i].Background = accent;
            }
        }

        var (peak, left, right) = _audioMeter.SampleLevels();
        double shapedPeak = Math.Pow(Math.Clamp(peak * 1.45, 0.0, 1.0), 0.72);
        double shapedLeft = Math.Pow(Math.Clamp(left * 1.45, 0.0, 1.0), 0.72);
        double shapedRight = Math.Pow(Math.Clamp(right * 1.45, 0.0, 1.0), 0.72);

        double attack = 1.0 - Math.Exp(-11.5 * clampedDt);
        double decay = 1.0 - Math.Exp(-2.6 * clampedDt);

        for (int i = 0; i < _vizScales.Length; i++)
        {
            double panBias = i switch
            {
                0 => shapedLeft * 0.88 + shapedPeak * 0.12,
                1 => shapedLeft * 0.55 + shapedPeak * 0.45,
                2 => shapedPeak,
                3 => shapedRight * 0.55 + shapedPeak * 0.45,
                _ => shapedRight * 0.88 + shapedPeak * 0.12
            };

            double slowDrift = 0.5 + 0.5 * Math.Sin((_vizPhaseRad * (0.85 + i * 0.14)) + i * 1.32);
            double reactiveFloor = 0.16 + slowDrift * 0.14;
            double target = Math.Clamp(reactiveFloor + panBias * (0.48 + slowDrift * 0.34), 0.16, 0.98);

            double current = _vizSmoothedLevels[i];
            double rate = target > current ? attack : decay;
            double next = current + (target - current) * rate;
            _vizSmoothedLevels[i] = next;
            _vizScales[i].ScaleY = next;
        }
    }

    private static Color ExtractDominantColor(byte[] imgBytes)
    {
        try
        {
            using var ms = new MemoryStream(imgBytes);
            using var bmp = new Bitmap(ms);
            long r = 0, g = 0, b = 0, count = 0;
            int stepX = Math.Max(1, bmp.Width / 8);
            int stepY = Math.Max(1, bmp.Height / 8);
            for (int y = 0; y < bmp.Height; y += stepY)
            {
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.R + px.G + px.B > 60)
                    {
                        r += px.R; g += px.G; b += px.B; count++;
                    }
                }
            }
            if (count > 0)
            {
                byte rr = (byte)Math.Clamp((int)(r / count) + 40, 80, 245);
                byte gg = (byte)Math.Clamp((int)(g / count) + 35, 80, 245);
                byte bb = (byte)Math.Clamp((int)(b / count) + 25, 70, 235);
                return Color.FromRgb(rr, gg, bb);
            }
        }
        catch { }
        return Color.FromRgb(34, 197, 94);
    }

    private static BitmapSource? LoadCenteredAlbumBitmap(byte[] bytes)
    {
        try
        {
            var raw = LoadBitmap(bytes);
            if (raw is null) return null;
            int w = raw.PixelWidth;
            int h = raw.PixelHeight;
            if (w <= 0 || h <= 0) return raw;
            if (w == h) return raw;

            int side = Math.Min(w, h);
            int cropX = Math.Max(0, (w - side) / 2);
            int cropY = Math.Max(0, (h - side) / 2);
            var cropped = new CroppedBitmap(raw, new Int32Rect(cropX, cropY, side, side));
            cropped.Freeze();
            return cropped;
        }
        catch
        {
            return LoadBitmap(bytes);
        }
    }

    private static BitmapImage? LoadBitmap(byte[] bytes)
    {
        try
        {
            var img = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    private static BitmapSource? CreateAmbientBlurBitmap(byte[] bytes)
    {
        try
        {
            const int size = 48;
            using var ms = new MemoryStream(bytes);
            using var src = new Bitmap(ms);
            using var small = new Bitmap(size, size);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(src, 0, 0, size, size);
            }

            var bufA = new byte[size * size * 4];
            var bufB = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    var px = small.GetPixel(x, y);
                    int idx = (y * size + x) * 4;
                    bufA[idx] = px.B;
                    bufA[idx + 1] = px.G;
                    bufA[idx + 2] = px.R;
                    bufA[idx + 3] = 255;
                }
            }

            // Two passes of 5x5 separable clamp-edge box blur over 48x48 buffer (~0.2 ms once per song)
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int b = 0, g = 0, r = 0, cnt = 0;
                        for (int dy = -2; dy <= 2; dy++)
                        {
                            int yy = Math.Clamp(y + dy, 0, size - 1);
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int xx = Math.Clamp(x + dx, 0, size - 1);
                                int idx = (yy * size + xx) * 4;
                                b += bufA[idx];
                                g += bufA[idx + 1];
                                r += bufA[idx + 2];
                                cnt++;
                            }
                        }
                        int outIdx = (y * size + x) * 4;
                        bufB[outIdx] = (byte)(b / cnt);
                        bufB[outIdx + 1] = (byte)(g / cnt);
                        bufB[outIdx + 2] = (byte)(r / cnt);
                        bufB[outIdx + 3] = 255;
                    }
                }
                Buffer.BlockCopy(bufB, 0, bufA, 0, bufA.Length);
            }

            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, bufA, size * 4);
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static string FormatTimer(int totalSeconds) => $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";

    private string FormatRate(double bytesPerSec)
    {
        if (_settings.NetworkInBits)
        {
            double bits = bytesPerSec * 8;
            return bits switch
            {
                < 1000 => $"{bits:F0} b/s",
                < 1_000_000 => $"{bits / 1000.0:F1} Kb/s",
                _ => $"{bits / 1_000_000.0:F1} Mb/s"
            };
        }
        return bytesPerSec switch
        {
            < 1024 => $"{bytesPerSec:F0} B/s",
            < 1024 * 1024 => $"{bytesPerSec / 1024.0:F1} KB/s",
            _ => $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s"
        };
    }

    private void Island_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverCloseTimer.Stop();
        _isCompactHovered = true;
        if (!_isExpanded && !_isMusicPlaying && !_hasActiveDownload && !_isHudActive && !string.IsNullOrWhiteSpace(_settings.HoverText))
        {
            SetCompactCenterText(_settings.HoverText.Trim(), "hover");
            UpdateCompactDesiredWidth();
        }
        if (!EffectiveReduceMotion)
        {
            _shellOpacitySpring.Target = 1.0;
            if (!_isExpanded && !_isHudActive) _hoverBreathSpring.Target = 1.0;
            EnsureRenderLoop();
        }
        else
        {
            HaloOuter.Opacity = 1.0;
        }
        if (!_isExpanded) _hoverOpenTimer.Start();
    }

    private void Island_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverOpenTimer.Stop();
        _isCompactHovered = false;
        if (!_isExpanded && !_isMusicPlaying && !_hasActiveDownload && !_isHudActive && !string.IsNullOrWhiteSpace(_settings.HoverText))
        {
            SetCompactCenterText(BuildCompactIdleText(DateTime.Now, _lastMetricsSnap), $"idle:{_settings.IdleShows}");
            UpdateCompactDesiredWidth();
        }
        if (_isExpanded && !IsEditingTextInput()) _hoverCloseTimer.Start();
        ApplyMorphTargets(snap: _settings.ReduceMotion ?? false);
    }

    private void CompactView_Click(object sender, MouseButtonEventArgs e) => SetExpanded(true);
    private void CloseDrawer_Click(object sender, MouseButtonEventArgs e) => SetExpanded(false);

    private void Island_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_isExpanded)
        {
            int step = e.Delta > 0 ? 4 : -4;
            int current = _lastObservedVolume ?? 50;
            int next = Math.Clamp(current + step, 0, 100);
            _controls.SetVolumeQueued(next);
            _lastObservedVolume = next;
            if (_settings.ShowVolumeHud)
            {
                ShowHud(HudKind.Volume, _loc.T("Volume"), $"{next}%");
            }
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(IslandShell);
        if (pos.Y <= 48)
        {
            StepVisibleTab(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isExpanded) return;

        if (e.Key == Key.Escape)
        {
            SetExpanded(false);
            e.Handled = true;
            return;
        }

        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;

        if (e.Key == Key.Left)
        {
            StepVisibleTab(-1);
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            StepVisibleTab(1);
            e.Handled = true;
        }
    }

    private void StepVisibleTab(int delta)
    {
        var visible = new List<CardPanel>();
        if (TabBtnMedia.Visibility == Visibility.Visible) visible.Add(CardPanel.Media);
        if (TabBtnWeb.Visibility == Visibility.Visible) visible.Add(CardPanel.Web);
        if (TabBtnNotifications.Visibility == Visibility.Visible) visible.Add(CardPanel.Notifications);
        if (TabBtnAgents.Visibility == Visibility.Visible) visible.Add(CardPanel.Agents);
        if (TabBtnShelf.Visibility == Visibility.Visible) visible.Add(CardPanel.Shelf);
        if (TabBtnClipboard.Visibility == Visibility.Visible) visible.Add(CardPanel.Clipboard);
        if (TabBtnWidgets.Visibility == Visibility.Visible) visible.Add(CardPanel.Widgets);
        if (TabBtnControls.Visibility == Visibility.Visible) visible.Add(CardPanel.Controls);
        if (TabBtnLauncher.Visibility == Visibility.Visible) visible.Add(CardPanel.Launcher);
        if (TabBtnDeck.Visibility == Visibility.Visible) visible.Add(CardPanel.Deck);
        if (TabBtnCall.Visibility == Visibility.Visible) visible.Add(CardPanel.Call);
        if (TabBtnChat.Visibility == Visibility.Visible) visible.Add(CardPanel.Chat);
        if (TabBtnSettings.Visibility == Visibility.Visible) visible.Add(CardPanel.Settings);
        if (visible.Count == 0) return;

        int idx = visible.IndexOf(_activePanel);
        int nextIdx = idx < 0 ? 0 : (idx + delta + visible.Count) % visible.Count;
        OpenPanel(visible[nextIdx], expandIfCollapsed: false);
    }

    private void OnDownloadCompleted(string fullPath, string fileName)
    {
        if (!_settings.WatchDownloads) return;

        if (_settings.DownloadsToShelf && File.Exists(fullPath))
        {
            _shelf.AddPaths([fullPath]);
            PanelShelf.Refresh(_shelf.Items, _loc);
        }

        RaiseNotification("Downloads", fileName, _loc.T("Saved"), HudKind.DownloadDone, showHud: true, playSound: false);
    }

    private void RunCleanRam()
    {
        var result = MemoryTrimmer.TrimNow();
        ShowHud(HudKind.Notification, _loc.T("Clean RAM"), $"{result.FreedMb:F1} MB");
    }

    private async Task RunClipboardOcrAsync(ClipboardItem item)
    {
        if (!item.IsImage || string.IsNullOrWhiteSpace(item.ImagePath) || !File.Exists(item.ImagePath))
        {
            return;
        }

        byte[] bytes = await File.ReadAllBytesAsync(item.ImagePath);
        string? text = await OcrService.RecognizeTextAsync(bytes);
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowHud(HudKind.Copied, "OCR", _loc.T("Nothing yet"));
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(text);
            if (_clipboard.AddText(text, _settings.ClipboardHistorySize, _settings.ClipboardKeepHours))
            {
                PanelClipboard.Refresh(_clipboard, _clipFilter, _loc, _settings.ClipboardList);
            }
            ShowHud(HudKind.Copied, "OCR", $"{text.Length} chars");
        }
        catch { }
    }

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tab)
        {
            OpenPanel(ParsePanel(tab));
        }
    }

    public void OpenSettingsWindow(string? initialCategory = null)
    {
        if (_isExpanded)
        {
            SetExpanded(false);
        }
        if (_settingsWindow is { IsVisible: true })
        {
            if (!string.IsNullOrWhiteSpace(initialCategory))
            {
                _settingsWindow.SelectCategory(initialCategory);
            }
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(
            _settings,
            _loc,
            ApplyExternalSettingsChange,
            onConnectObs: ConnectObsAndReportAsync,
            onStartupToggle: enabled =>
            {
                _startup.SetEnabled(enabled);
                _settings.RunAtStartup = _startup.IsEnabled();
            },
            initialCategory: initialCategory,
            onTestNotification: TriggerTestNotification,
            onGetDiscordState: () => _discord.GetSnapshot(),
            onConnectDiscord: () => _discord.Connect(_settings.DiscordClientId, _settings.DiscordClientSecret, _settings, userInitiated: true),
            onDisconnectDiscord: () => _discord.Disconnect(disableAutoConnect: true, _settings));
        _settingsWindow.Show();
    }

    private void SetPrivacyDotVisible(bool show)
    {
        if (_isPrivacyDotVisible == show) return;
        _isPrivacyDotVisible = show;
        if (show)
        {
            SmoothReveal.ShowAnimated(PrivacyDot, 190, offsetY: 0, startScale: 0.45, allowHitTest: false);
        }
        else
        {
            SmoothReveal.HideAnimated(PrivacyDot, 160, offsetY: 0, endScale: 0.45);
        }
    }

    private void SetCompactVisualizerVisible(bool show)
    {
        if (_isVisualizerVisible == show) return;
        _isVisualizerVisible = show;
        if (show)
        {
            SmoothReveal.ShowAnimated(CompactVisualizer, 200, offsetY: 0, startScale: 0.85, allowHitTest: false);
        }
        else
        {
            SmoothReveal.HideAnimated(CompactVisualizer, 160, offsetY: 0, endScale: 0.85);
        }
    }

    private void SetCompactCenterText(string text, string modeKey)
    {
        bool modeChanged = !string.Equals(_lastCompactModeKey, modeKey, StringComparison.Ordinal);
        _lastCompactModeKey = modeKey;
        CompactCenterText.Text = text;
        if (modeChanged && !_isInitializingUi && CompactView.IsVisible)
        {
            SmoothReveal.FadeIn(CompactCenterText, 0, 175, fromOpacity: 0.2);
        }
    }

    private static BitmapImage CreateDefaultCompactLogo()
    {
        var bmp = new BitmapImage(new Uri("pack://application:,,,/Assets/logo-128.png"));
        bmp.Freeze();
        return bmp;
    }

    private async Task RefreshMediaOnlyAsync()
    {
        if (_isMediaRefreshRunning)
        {
            _mediaRefreshQueued = true;
            return;
        }
        _isMediaRefreshRunning = true;
        try
        {
            do
            {
                _mediaRefreshQueued = false;
                var media = await _media.GetCurrentAsync();
                await ApplyMediaSnapshotAsync(media, DateTime.Now, _lastActiveDownload, _lastMetricsSnap);
            }
            while (_mediaRefreshQueued);
        }
        catch { }
        finally
        {
            _isMediaRefreshRunning = false;
        }
    }

    private async Task ApplyMediaSnapshotAsync(
        MediaStateSnapshot media,
        DateTime now,
        ActiveDownloadInfo? activeDownload,
        SystemMetricsSnapshot? snap)
    {
        _lastMedia = media;
        bool hasTrack = media.HasSession && !string.IsNullOrWhiteSpace(media.Title);
        _isMusicPlaying = hasTrack && media.IsPlaying;
        _showVisualizer = _isMusicPlaying && !EffectiveReduceMotion && !string.Equals(_settings.Visualizer, "off", StringComparison.OrdinalIgnoreCase);
        SetCompactVisualizerVisible(_showVisualizer);
        if (_showVisualizer) EnsureRenderLoop();

        if (hasTrack)
        {
            if (media.ThumbnailBytes is not null && !ReferenceEquals(media.ThumbnailBytes, _lastThumbBytes))
            {
                _lastThumbBytes = media.ThumbnailBytes;
                _mediaAlbumBmp = LoadCenteredAlbumBitmap(media.ThumbnailBytes);
                if (_mediaAlbumBmp is not null)
                {
                    IslandAmbientArtImg.Source = CreateAmbientBlurBitmap(media.ThumbnailBytes) ?? _mediaAlbumBmp;
                    var dominant = ExtractDominantColor(media.ThumbnailBytes);
                    _mediaAlbumBrush = new SolidColorBrush(dominant);
                    _mediaAlbumBrush.Freeze();

                    var glow = new RadialGradientBrush(
                        Color.FromArgb(145, dominant.R, dominant.G, dominant.B),
                        Color.FromArgb(0, dominant.R, dominant.G, dominant.B))
                    {
                        GradientOrigin = new System.Windows.Point(0.24, 0.45),
                        Center = new System.Windows.Point(0.24, 0.45),
                        RadiusX = 0.72,
                        RadiusY = 0.85
                    };
                    glow.Freeze();
                    IslandAmbientColorTint.Background = glow;
                }
            }
            else if (media.ThumbnailBytes is null && _lastThumbBytes is not null)
            {
                ClearCachedAlbumArt();
            }

            if (media.IsPlaying)
            {
                SetCompactCenterText(media.Title, $"media:{media.Title}");
                var targetArt = _mediaAlbumBmp ?? DefaultCompactLogo;
                if (!ReferenceEquals(CompactArtImg.Source, targetArt))
                {
                    CompactArtImg.Source = targetArt;
                    if (!_isInitializingUi && IsVisible && _mediaAlbumBmp is not null)
                    {
                        SmoothReveal.PulseImageChange(CompactArtImg, 220);
                    }
                }
            }
            else
            {
                // Paused: quickly return compact capsule to clean non-playing formatting while keeping track in expanded Media view
                ApplyCompactIdleContentAndArt(now, activeDownload, snap);
            }

            if (_isExpanded && _activePanel == CardPanel.Media && _mediaAlbumBmp is not null)
            {
                _ambientOpacitySpring.Target = media.IsPlaying ? 1.0 : 0.52;
                EnsureRenderLoop();
            }
        }
        else
        {
            // Media app closed or playback cleared: reset all artwork, ambient glow, and compact formatting immediately
            ClearCachedAlbumArt();
            if (string.Equals(_settings.IdleShows, "weather", StringComparison.OrdinalIgnoreCase))
            {
                _lastWeather = await _weather.GetWeatherAsync(_settings.WeatherLatitude, _settings.WeatherLongitude, _settings.WeatherFahrenheit);
            }
            ApplyCompactIdleContentAndArt(now, activeDownload, snap);
            _ambientOpacitySpring.Target = 0.0;
            EnsureRenderLoop();
        }

        UpdateCompactDesiredWidth();
        PanelMedia.UpdateMedia(media, _mediaAlbumBrush ?? GetAccentBrush(), _mediaAlbumBmp, _mediaAlbumBrush, _loc);

        if (_customTaskbar is { IsVisible: true })
        {
            _customTaskbar.UpdateNowPlaying(media.Title, media.Artist, media.IsPlaying, _mediaAlbumBmp);
        }
    }

    private void ApplyCompactIdleContentAndArt(DateTime now, ActiveDownloadInfo? activeDownload, SystemMetricsSnapshot? snap)
    {
        if (!ReferenceEquals(CompactArtImg.Source, DefaultCompactLogo))
        {
            CompactArtImg.Source = DefaultCompactLogo;
        }
        if (activeDownload is not null)
        {
            SetCompactCenterText(
                $"{DownloadsWatcherService.FormatRate(activeDownload.BytesPerSecond)} · {activeDownload.FileName}",
                $"dl:{activeDownload.FileName}");
        }
        else if (_isCompactHovered && !_isExpanded && !string.IsNullOrWhiteSpace(_settings.HoverText))
        {
            SetCompactCenterText(_settings.HoverText.Trim(), "hover");
        }
        else
        {
            SetCompactCenterText(BuildCompactIdleText(now, snap), $"idle:{_settings.IdleShows}");
        }
    }

    private void ClearCachedAlbumArt()
    {
        _lastThumbBytes = null;
        _mediaAlbumBmp = null;
        _mediaAlbumBrush = null;
        if (!ReferenceEquals(CompactArtImg.Source, DefaultCompactLogo))
        {
            CompactArtImg.Source = DefaultCompactLogo;
        }
        IslandAmbientArtImg.Source = null;
        IslandAmbientColorTint.Background = System.Windows.Media.Brushes.Transparent;
    }

    private void OpenNotificationApp(AppNotificationItem item)
    {
        _notifications.MarkAllRead();
        UpdateNotificationsBadge();

        string appName = item.AppName?.Trim() ?? string.Empty;
        string? aumid = item.AppAumid?.Trim();

        if (string.Equals(appName, "Float Pixel", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(appName, "NotchPixel", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(item.Title, _loc.T("Focus timer"), StringComparison.OrdinalIgnoreCase))
            {
                OpenPanel(CardPanel.Widgets, expandIfCollapsed: true);
            }
            return;
        }

        SetExpanded(false);

        try
        {
            string appNorm = ShortcutVisualHelper.NormalizeToken(appName);
            if (appNorm.Length >= 2)
            {
                var openWindows = _windowEnumerator.EnumerateWindows();
                var matchingWin = openWindows.FirstOrDefault(w =>
                {
                    string titleNorm = ShortcutVisualHelper.NormalizeToken(w.Title);
                    return titleNorm.Contains(appNorm, StringComparison.OrdinalIgnoreCase);
                });
                if (matchingWin is not null)
                {
                    _windowEnumerator.ActivateWindow(matchingWin.Hwnd);
                    return;
                }

                // Also match by running process executable name (e.g., chrome / spotify / discord / Code)
                foreach (var proc in Process.GetProcesses())
                {
                    try
                    {
                        string pNorm = ShortcutVisualHelper.NormalizeToken(proc.ProcessName);
                        if (proc.MainWindowHandle != IntPtr.Zero &&
                            (pNorm.Equals(appNorm, StringComparison.OrdinalIgnoreCase) ||
                             (appNorm.Length >= 3 && (pNorm.Contains(appNorm, StringComparison.OrdinalIgnoreCase) ||
                                                      appNorm.Contains(pNorm, StringComparison.OrdinalIgnoreCase)))))
                        {
                            _windowEnumerator.ActivateWindow(proc.MainWindowHandle);
                            return;
                        }
                    }
                    catch { }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(aumid))
            {
                if (File.Exists(aumid))
                {
                    Process.Start(new ProcessStartInfo(aumid) { UseShellExecute = true });
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{aumid}") { UseShellExecute = true });
                return;
            }

            if (!string.IsNullOrWhiteSpace(appName))
            {
                string? lnk = ShortcutVisualHelper.FindMatchingStartMenuShortcut(appName);
                if (!string.IsNullOrWhiteSpace(lnk))
                {
                    Process.Start(new ProcessStartInfo(lnk) { UseShellExecute = true });
                    return;
                }
            }
        }
        catch { }
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    private void Island_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            SetExpanded(true);
            OpenPanel(CardPanel.Shelf);
        }
    }

    private void Island_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            _shelf.AddPaths(files);
            PanelShelf.Refresh(_shelf.Items, _loc);
            OpenPanel(CardPanel.Shelf);
        }
    }

    private async void HandleDeckCommand(string cmd)
    {
        switch (cmd.ToLowerInvariant())
        {
            case "prev": await _media.PreviousTrackAsync(); break;
            case "playpause": await _media.TogglePlayPauseAsync(); break;
            case "next": await _media.NextTrackAsync(); break;
            case "mute": _controls.ToggleSpeakerMute(); break;
            case "voldown": keybd_event(0xAE, 0, 0, UIntPtr.Zero); keybd_event(0xAE, 0, 2, UIntPtr.Zero); break;
            case "volup": keybd_event(0xAF, 0, 0, UIntPtr.Zero); keybd_event(0xAF, 0, 2, UIntPtr.Zero); break;
            case "lock": LockWorkStation(); break;
        }
    }
}
