using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Entitlement;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Settings;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;

namespace FloatPixel;

public partial class SettingsWindow : Window
{
    private readonly NotchSettings _settings;
    private readonly LocalizationService _loc;
    private readonly Action _onSettingsChanged;
    private readonly Func<Task<string>>? _onConnectObs;
    private readonly Action<bool>? _onStartupToggle;
    private string _activeCategory = "General";

    private static readonly string[] Categories =
    [
        "General", "Accessibility", "Appearance", "Island", "Taskbar",
        "Panels", "Widgets", "Wallpaper", "Calls", "Streaming",
        "Gaming", "AI agents", "Tools", "Keys", "About"
    ];

    public SettingsWindow(
        NotchSettings settings,
        LocalizationService loc,
        Action onSettingsChanged,
        Func<Task<string>>? onConnectObs = null,
        Action<bool>? onStartupToggle = null,
        string? initialCategory = null)
    {
        InitializeComponent();
        _settings = settings;
        _loc = loc;
        _onSettingsChanged = onSettingsChanged;
        _onConnectObs = onConnectObs;
        _onStartupToggle = onStartupToggle;

        if (!string.IsNullOrWhiteSpace(initialCategory) &&
            Categories.Contains(initialCategory, StringComparer.Ordinal))
        {
            _activeCategory = initialCategory;
        }

        Title = _loc.T("Float Pixel settings");
        BuildSidebar();
        RenderCategory(_activeCategory);
    }

    public void SelectCategory(string category)
    {
        if (!Categories.Contains(category, StringComparer.Ordinal)) return;
        _activeCategory = category;
        BuildSidebar();
        RenderCategory(category);
    }

    private static Brush ResBrush(string key) => (Brush)System.Windows.Application.Current.FindResource(key);

    private void BuildSidebar()
    {
        SidebarList.Children.Clear();
        var query = SearchBox?.Text?.Trim() ?? string.Empty;

        var activeBg = ResBrush("PillBgBrush");
        var activeFg = ResBrush("TextPrimaryBrush");
        var mutedFg = ResBrush("TextMutedBrush");
        var accent = ResBrush("ActiveAccentBrush");

        foreach (var cat in Categories)
        {
            var translated = _loc.T(cat);
            if (!string.IsNullOrEmpty(query) &&
                !cat.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !translated.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool active = string.Equals(cat, _activeCategory, StringComparison.Ordinal);
            var btn = new System.Windows.Controls.Button
            {
                Background = active ? activeBg : Brushes.Transparent,
                Foreground = active ? activeFg : mutedFg,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 7, 12, 7),
                Margin = new Thickness(0, 1, 0, 1),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = translated,
                FontSize = 13,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });

            if (active)
            {
                var dot = new Border
                {
                    Width = 5,
                    Height = 5,
                    CornerRadius = new CornerRadius(1),
                    Background = accent,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(dot, 1);
                row.Children.Add(dot);
            }

            btn.Content = row;
            btn.Click += (_, _) =>
            {
                _activeCategory = cat;
                BuildSidebar();
                RenderCategory(cat);
            };
            SidebarList.Children.Add(btn);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => BuildSidebar();

    private void RenderCategory(string category)
    {
        ContentHost.Children.Clear();
        switch (category)
        {
            case "General": RenderGeneral(); break;
            case "Accessibility": RenderAccessibility(); break;
            case "Appearance": RenderAppearance(); break;
            case "Island": RenderIsland(); break;
            case "Taskbar": RenderTaskbar(); break;
            case "Panels": RenderPanels(); break;
            case "Widgets": RenderWidgets(); break;
            case "Wallpaper": RenderWallpaper(); break;
            case "Calls": RenderCalls(); break;
            case "Streaming": RenderStreaming(); break;
            case "Gaming": RenderGaming(); break;
            case "AI agents": RenderAgents(); break;
            case "Tools": RenderTools(); break;
            case "Keys": RenderKeys(); break;
            case "About": RenderAbout(); break;
        }
    }

    private void RenderGeneral()
    {
        AddSectionHeader(_loc.T("Language").ToUpperInvariant());
        var langs = new List<string> { "auto" };
        langs.AddRange(_loc.AvailableLanguages);
        AddDropdownRow(_loc.T("Language"), _loc.T("The island, its notices and this window. Changes apply straight away."), langs, _settings.Language, val =>
        {
            _settings.Language = val;
            _loc.SetLanguage(Assembly.GetExecutingAssembly(), val);
            Title = _loc.T("Float Pixel settings");
            SaveAndNotify();
            BuildSidebar();
            RenderCategory(_activeCategory);
        });

        AddSectionHeader(_loc.T("General").ToUpperInvariant());
        AddToggleRow(_loc.T("Run at startup"), _loc.T("You can change this any time in Settings, General."), _settings.RunAtStartup, v =>
        {
            _settings.RunAtStartup = v;
            _onStartupToggle?.Invoke(v);
            SaveAndNotify();
        });
        AddToggleRow(_loc.T("Slim strip under maximized windows"), _loc.T("Collapse to a thin line so the island never covers browser tabs. Rest the cursor on it to open."), _settings.SlimWhenCovered, v => { _settings.SlimWhenCovered = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Hide in fullscreen apps and games"), _loc.T("Hide the island when another app is fullscreen."), _settings.HideInFullscreen, v => { _settings.HideInFullscreen = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Hidden until hover"), _loc.T("Dim the resting pill along the top edge until the cursor touches it."), _settings.HiddenUntilHover, v => { _settings.HiddenUntilHover = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("When the island opens"), _loc.T("Last tab opens where you left off. Music opens on the music card."), ["last", "music"], _settings.OpenOn, v => { _settings.OpenOn = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Volume"), _loc.T("Show volume in the island (hide Windows popup)"), _settings.ShowVolumeHud, v => { _settings.ShowVolumeHud = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Battery"), _loc.T("Show charger plug/unplug and low-battery alerts in the island."), _settings.ShowBatteryHud, v => { _settings.ShowBatteryHud = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Caps Lock / Num Lock"), _loc.T("Show a brief HUD when toggling Caps Lock or Num Lock."), _settings.ShowLockKeysHud, v => { _settings.ShowLockKeysHud = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Mirror Windows notifications"), _loc.T("Mirror system toast notifications to the Notifications panel and island HUD."), _settings.MirrorNotifications, v => { _settings.MirrorNotifications = v; SaveAndNotify(); });
    }

    private void RenderAccessibility()
    {
        AddSectionHeader(_loc.T("Accessibility").ToUpperInvariant());
        AddToggleRow(_loc.T("Reduce motion"), _loc.T("Minimize spring morph, tab slide, and pixel visualizer animations."), _settings.ReduceMotion ?? false, v => { _settings.ReduceMotion = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Animation speed"), _loc.T("Speed of island open, collapse, and tab transitions."), ["fast", "normal", "slow"], _settings.AnimationSpeed, v => { _settings.AnimationSpeed = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Hide from screenshots and recordings"), _loc.T("You still see the island; screenshots, screen recordings, streams and screen sharing do not."), _settings.HideFromCaptures, v => { _settings.HideFromCaptures = v; SaveAndNotify(); });
    }

    private void RenderAppearance()
    {
        AddSectionHeader(_loc.T("Appearance").ToUpperInvariant());
        AddSegmentedRow(_loc.T("Shape"), _loc.T("Island or Notch along the top edge."), ["Island", "Notch"], _settings.Shape, v => { _settings.Shape = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Size"), _loc.T("The pill, the card and its text scale together."), 75, 150, _settings.Size, v => { _settings.Size = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Open size"), _loc.T("How big the island grows when it opens."), 75, 150, _settings.OpenSize, v => { _settings.OpenSize = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Corners"), _loc.T("Roundness of the compact pill and expanded card."), 0, 100, _settings.CornerRoundness, v => { _settings.CornerRoundness = v; SaveAndNotify(); });
        AddDropdownRow(_loc.T("When resting, show"), _loc.T("What appears on the compact pill when nothing is playing."), ["empty", "clock", "weather", "stats", "battery"], _settings.IdleShows, v => { _settings.IdleShows = v; SaveAndNotify(); });
        AddDropdownRow(_loc.T("Font"), _loc.T("Typeface from recovered package assets."), ["geist", "inter", "manrope", "notosans", "nunito", "roboto", "quicksand"], _settings.Font, v => { _settings.Font = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Surface"), _loc.T("Choose the island surface tone."), ["black", "glass", "graphite"], _settings.Surface, v => { _settings.Surface = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Glass opacity"), _loc.T("Translucency when Surface is set to glass."), 10, 95, _settings.GlassBlur, v => { _settings.GlassBlur = v; SaveAndNotify(); });
        AddDropdownRow(_loc.T("Accent"), _loc.T("Accent indicator color for active tabs and progress."), ["green", "white", "blue", "purple", "pink", "orange", "teal"], _settings.Accent, v => { _settings.Accent = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Visualizer"), _loc.T("Compact pill audio visualizer style."), ["pixels", "off"], _settings.Visualizer, v => { _settings.Visualizer = v; SaveAndNotify(); });
    }

    private void RenderIsland()
    {
        AddSectionHeader(_loc.T("Island").ToUpperInvariant());
        AddSegmentedRow(_loc.T("Position"), _loc.T("Horizontal alignment along the top of your screen."), ["Left", "Center", "Right"], _settings.Position, v => { _settings.Position = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Top gap"), _loc.T("Distance from the top screen edge (dip)."), 0, 32, _settings.TopGapDip, v => { _settings.TopGapDip = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Open delay"), _loc.T("How long the cursor rests before opening the island (ms)."), 50, 600, _settings.HoverDelayMs, v => { _settings.HoverDelayMs = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("All monitors"), _loc.T("Follow your active cursor across multiple displays while resting."), _settings.AllMonitors, v => { _settings.AllMonitors = v; SaveAndNotify(); });
        AddInfoRow(_loc.T("Always on top"), _loc.T("Keep the island floating above normal windows."));
    }

    private void RenderTaskbar()
    {
        AddSectionHeader(_loc.T("Taskbar").ToUpperInvariant());
        AddToggleRow(_loc.T("Float Pixel taskbar"), _loc.T("A notch along the bottom of your main screen in place of Windows' taskbar, in the island's look."), _settings.TaskbarEnabled, v => { _settings.TaskbarEnabled = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Auto-hide"), _loc.T("Hide the Float Pixel taskbar until the cursor reaches the bottom edge."), _settings.TaskbarAutoHide, v => { _settings.TaskbarAutoHide = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Show every tray icon"), _loc.T("Show media pill, focus timer, and clock on the Float Pixel taskbar."), _settings.TaskbarShowTray, v => { _settings.TaskbarShowTray = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Time format"), _loc.T("Every clock on the island follows this: the clock widget, the game strip, reminders and event times."), ["system", "12h", "24h"], _settings.TimeFormat, v => { _settings.TimeFormat = v; SaveAndNotify(); });
    }

    private void RenderPanels()
    {
        AddSectionHeader(_loc.T("Panels").ToUpperInvariant());
        AddToggleRow(_loc.T("Web tab"), _loc.T("Add a site: any page, signed in, one click away."), _settings.WebPanel, v => { _settings.WebPanel = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Shelf"), _loc.T("A shelf for files"), _settings.ShelfEnabled, v => { _settings.ShelfEnabled = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Watch Downloads"), _loc.T("Show active downloads on the island and notify when saved."), _settings.WatchDownloads, v => { _settings.WatchDownloads = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Downloads to shelf"), _loc.T("Automatically place finished Downloads files on the Shelf."), _settings.DownloadsToShelf, v => { _settings.DownloadsToShelf = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Captures to shelf"), _loc.T("Automatically place new screenshots on the Shelf."), _settings.CapturesToShelf, v => { _settings.CapturesToShelf = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Clipboard history"), _loc.T("Files and clipboard"), _settings.ClipboardEnabled, v => { _settings.ClipboardEnabled = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("List"), _loc.T("Show clipboard history as a compact 2-column list instead of cards."), _settings.ClipboardList, v => { _settings.ClipboardList = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Clipboard history size"), _loc.T("Maximum unpinned items retained."), 6, 40, _settings.ClipboardHistorySize, v => { _settings.ClipboardHistorySize = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Controls tab"), _loc.T("Brightness and volume sliders, switches for Wi-Fi, Bluetooth, night light, focus assist and mute, in the card"), _settings.ControlsPanel, v => { _settings.ControlsPanel = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Apps and shortcuts"), _loc.T("Every app in your Start menu, Store apps too."), _settings.LauncherPanel, v => { _settings.LauncherPanel = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Deck tab"), _loc.T("Your phone, as a deck for this PC"), _settings.DeckPanel, v => { _settings.DeckPanel = v; SaveAndNotify(); });
    }

    private void RenderWidgets()
    {
        AddSectionHeader(_loc.T("Widgets").ToUpperInvariant());
        AddToggleRow(_loc.T("Date"), _loc.T("Show the 7-day calendar strip."), _settings.ShowDateWidget, v => { _settings.ShowDateWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Focus timer"), _loc.T("A Pomodoro timer you start on the island"), _settings.ShowTimerWidget, v => { _settings.ShowTimerWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Weather"), _loc.T("Live local weather via Open-Meteo."), _settings.ShowWeatherWidget, v => { _settings.ShowWeatherWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Stats"), _loc.T("Live CPU, GPU, RAM, and network sparklines."), _settings.ShowStatsWidget, v => { _settings.ShowStatsWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Fahrenheit"), _loc.T("Show temperatures in °F instead of °C."), _settings.WeatherFahrenheit, v => { _settings.WeatherFahrenheit = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Time format"), _loc.T("System, 12-hour, or 24-hour clock."), ["system", "12h", "24h"], _settings.TimeFormat, v => { _settings.TimeFormat = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Focus minutes"), _loc.T("Pomodoro focus length."), 5, 90, _settings.FocusMinutes, v => { _settings.FocusMinutes = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Break minutes"), _loc.T("Pomodoro break length."), 1, 30, _settings.BreakMinutes, v => { _settings.BreakMinutes = v; SaveAndNotify(); });
        AddTextInputRow(_loc.T("Note"), _loc.T("Quick note displayed on the Widgets card."), _settings.NoteText, _loc.T("Done"), val =>
        {
            _settings.NoteText = val;
            SaveAndNotify();
        });
    }

    private void RenderWallpaper()
    {
        AddSectionHeader(_loc.T("Wallpaper").ToUpperInvariant());
        AddToggleRow(_loc.T("Live wallpaper"), _loc.T("Play a live wallpaper"), _settings.WallpaperEnabled, v => { _settings.WallpaperEnabled = v; SaveAndNotify(); });

        var pickerGrid = CreateSettingRowGrid(
            _loc.T("Video"),
            string.IsNullOrWhiteSpace(_settings.WallpaperPath)
                ? _loc.T("Choose a video for the live wallpaper")
                : _settings.WallpaperPath);

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var chooseBtn = new System.Windows.Controls.Button
        {
            Content = _loc.T("Choose a video…"),
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(0, 0, 6, 0)
        };
        chooseBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = _loc.T("Choose a video for the live wallpaper"),
                Filter = "Video files|*.mp4;*.webm;*.mov;*.mkv;*.wmv;*.avi|All files|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                _settings.WallpaperPath = dlg.FileName;
                _settings.WallpaperEnabled = true;
                SaveAndNotify();
                RenderCategory(_activeCategory);
            }
        };
        btnBar.Children.Add(chooseBtn);

        if (!string.IsNullOrWhiteSpace(_settings.WallpaperPath))
        {
            var clearBtn = new System.Windows.Controls.Button
            {
                Content = _loc.T("Clear"),
                Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle")
            };
            clearBtn.Click += (_, _) =>
            {
                _settings.WallpaperPath = string.Empty;
                _settings.WallpaperEnabled = false;
                SaveAndNotify();
                RenderCategory(_activeCategory);
            };
            btnBar.Children.Add(clearBtn);
        }

        Grid.SetColumn(btnBar, 1);
        pickerGrid.Children.Add(btnBar);
        ContentHost.Children.Add(WrapRow(pickerGrid));

        AddSliderRow(_loc.T("Volume"), _loc.T("Audio volume for the live wallpaper (0 = muted)."), 0, 100, _settings.WallpaperVolume, v => { _settings.WallpaperVolume = v; SaveAndNotify(); });
        AddSliderRow("Dim", _loc.T("Darkness overlay over the live wallpaper (%)."), 0, 90, _settings.WallpaperDim, v => { _settings.WallpaperDim = v; SaveAndNotify(); });
    }

    private void RenderCalls()
    {
        AddSectionHeader(_loc.T("Calls").ToUpperInvariant());
        AddToggleRow(_loc.T("Privacy indicator"), _loc.T("Show a live dot when your camera or microphone is active."), _settings.PrivacyIndicator, v => { _settings.PrivacyIndicator = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Call tab"), _loc.T("Test your mic and speaker before you join."), _settings.ShowCallActivity, v => { _settings.ShowCallActivity = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Check camera"), _loc.T("Enable quick camera verification in Calls."), _settings.CameraEnabled, v => { _settings.CameraEnabled = v; SaveAndNotify(); });
    }

    private void RenderStreaming()
    {
        AddSectionHeader(_loc.T("Streaming").ToUpperInvariant());
        AddToggleRow(_loc.T("Hide from screenshots and recordings"), _loc.T("You still see the island; screenshots, screen recordings, streams and screen sharing do not."), _settings.HideFromCaptures, v => { _settings.HideFromCaptures = v; SaveAndNotify(); });

        AddSectionHeader(_loc.T("OBS Studio").ToUpperInvariant());
        AddToggleRow(_loc.T("Connect to OBS"), _loc.T("In OBS, open Tools > WebSocket Server Settings and tick Enable WebSocket server. Nothing else is needed."), _settings.ObsEnabled, v => { _settings.ObsEnabled = v; SaveAndNotify(); });
        AddTextInputRow("OBS Port", _loc.T("Default OBS WebSocket v5 port is 4455."), _settings.ObsPort.ToString(), _loc.T("Done"), val =>
        {
            if (int.TryParse(val, out int port) && port is >= 1 and <= 65535)
            {
                _settings.ObsPort = port;
                SaveAndNotify();
            }
        }, inputWidth: 90);

        if (_onConnectObs is not null)
        {
            var obsRow = CreateSettingRowGrid(_loc.T("Connect OBS…"), _loc.T("Test the local OBS WebSocket v5 connection now."));
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var statusLbl = new TextBlock
            {
                Text = string.Empty,
                Foreground = ResBrush("TextMutedBrush"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                MaxWidth = 220,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var testBtn = new System.Windows.Controls.Button
            {
                Content = _loc.T("Connect OBS…"),
                Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle")
            };
            testBtn.Click += async (_, _) =>
            {
                testBtn.IsEnabled = false;
                statusLbl.Text = _loc.T("OBS: waiting for OBS…");
                var msg = await _onConnectObs();
                statusLbl.Text = msg;
                testBtn.IsEnabled = true;
            };
            right.Children.Add(statusLbl);
            right.Children.Add(testBtn);
            Grid.SetColumn(right, 1);
            obsRow.Children.Add(right);
            ContentHost.Children.Add(WrapRow(obsRow));
        }

        AddSectionHeader(_loc.T("Chat").ToUpperInvariant());
        AddToggleRow(_loc.T("Chat"), _loc.T("Show the live stream chat tab on the island."), _settings.ChatEnabled, v => { _settings.ChatEnabled = v; SaveAndNotify(); });
        AddTextInputRow(_loc.T("Twitch channel"), _loc.T("Enter your Twitch channel name for anonymous read-only IRC chat."), _settings.TwitchChannel, _loc.T("Done"), val =>
        {
            _settings.TwitchChannel = val.Trim();
            SaveAndNotify();
        });
        AddTextInputRow(_loc.T("YouTube channel"), _loc.T("Optional YouTube handle or channel reference."), _settings.YouTubeChannel, _loc.T("Done"), val =>
        {
            _settings.YouTubeChannel = val.Trim();
            SaveAndNotify();
        });
        AddToggleRow(_loc.T("Lyrics"), _loc.T("Fetch synced and plain lyrics automatically via LRCLIB."), _settings.LyricsEnabled, v => { _settings.LyricsEnabled = v; SaveAndNotify(); });
        AddSliderRow("Deck companion port", "Local HTTP port for Float Pixel Deck.", 1024, 65000, _settings.NotifyPort, v => { _settings.NotifyPort = v; SaveAndNotify(); });
    }

    private void RenderGaming()
    {
        AddSectionHeader(_loc.T("Gaming").ToUpperInvariant());
        AddToggleRow(_loc.T("Gamer overlay in fullscreen games"), _loc.T("In a game the island becomes a slim strip with your FPS, CPU and GPU, or hides completely. Your mouse stays in the game."), _settings.GamerOverlay, v => { _settings.GamerOverlay = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Position"), _loc.T("Corner or center placement of the telemetry strip."), ["TopLeft", "TopCenter", "TopRight"], _settings.StripPosition, v => { _settings.StripPosition = v; SaveAndNotify(); });
        AddSliderRow("Strip opacity", _loc.T("Transparency of the gaming telemetry strip (%)."), 20, 100, _settings.StripOpacity, v => { _settings.StripOpacity = v; SaveAndNotify(); });

        AddSectionHeader(_loc.T("What the overlay shows").ToUpperInvariant());
        AddToggleRow("FPS", _loc.T("Show FPS counter pill on the game strip."), _settings.OverlayFps, v => { _settings.OverlayFps = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Frametime graph"), _loc.T("Show frame pacing in milliseconds."), _settings.OverlayFrametime, v => { _settings.OverlayFrametime = v; SaveAndNotify(); });
        AddToggleRow("CPU", _loc.T("Show live CPU usage in Widgets and compact strip."), _settings.OverlayCpu, v => { _settings.OverlayCpu = v; SaveAndNotify(); });
        AddToggleRow("GPU", _loc.T("Show live GPU Engine utilization."), _settings.OverlayGpu, v => { _settings.OverlayGpu = v; SaveAndNotify(); });
        AddToggleRow("RAM", _loc.T("Show memory percentage and GB usage."), _settings.OverlayRam, v => { _settings.OverlayRam = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Network"), _loc.T("Show download speed pill on the game strip."), _settings.OverlayNetwork, v => { _settings.OverlayNetwork = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Upload"), _loc.T("Show upload speed pill on the game strip."), _settings.OverlayUpload, v => { _settings.OverlayUpload = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Clock"), _loc.T("Show time on the game strip."), _settings.OverlayClock, v => { _settings.OverlayClock = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Network speed in bits"), _loc.T("Show Mbps/Kbps instead of MB/s and KB/s."), _settings.NetworkInBits, v => { _settings.NetworkInBits = v; SaveAndNotify(); });
    }

    private void RenderAgents()
    {
        AddSectionHeader(_loc.T("AI agents").ToUpperInvariant());
        AddToggleRow(_loc.T("Show AI agents"), _loc.T("Detect active Antigravity, Claude, Codex, and Cursor sessions."), _settings.AgentsEnabled, v => { _settings.AgentsEnabled = v; SaveAndNotify(); });
        AddToggleRow("Notify on completion", _loc.T("Post an island notification when an AI agent finishes."), _settings.AgentsNotifyDone, v => { _settings.AgentsNotifyDone = v; SaveAndNotify(); });
    }

    private void RenderTools()
    {
        AddSectionHeader(_loc.T("Tools").ToUpperInvariant());
        AddToggleRow(_loc.T("Time left"), _loc.T("Windows' estimate under the percentage in the battery HUD."), _settings.BatteryEstimate, v => { _settings.BatteryEstimate = v; SaveAndNotify(); });

        AddTextInputRow(_loc.T("Note"), _loc.T("Persistent quick note synced with the Widgets panel."), _settings.NoteText, _loc.T("Done"), val =>
        {
            _settings.NoteText = val;
            SaveAndNotify();
        });

        AddSectionHeader(_loc.T("Snippets").ToUpperInvariant());
        var addRow = CreateSettingRowGrid(_loc.T("Snippets"), _loc.T("Bookmark a text card, or add snippets in Settings."));
        var addControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var snippetBox = CreateStyledTextBox(string.Empty, 190);
        var addBtn = new System.Windows.Controls.Button
        {
            Content = _loc.T("Add"),
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        addBtn.Click += (_, _) =>
        {
            var text = snippetBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!_settings.Snippets.Any(s => string.Equals(s?.Trim(), text, StringComparison.Ordinal)))
            {
                _settings.Snippets.Add(text);
                SaveAndNotify();
                RenderCategory(_activeCategory);
            }
        };
        addControls.Children.Add(snippetBox);
        addControls.Children.Add(addBtn);
        Grid.SetColumn(addControls, 1);
        addRow.Children.Add(addControls);
        ContentHost.Children.Add(WrapRow(addRow));

        if (_settings.Snippets.Count == 0)
        {
            AddInfoRow(_loc.T("No snippets yet"), _loc.T("Bookmark a text card, or add snippets in Settings."));
        }
        else
        {
            foreach (var snippet in _settings.Snippets.ToList())
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new TextBlock
                {
                    Text = snippet,
                    Foreground = ResBrush("TextSecondaryBrush"),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                });

                var removeBtn = new System.Windows.Controls.Button
                {
                    Content = _loc.T("Remove"),
                    Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle")
                };
                var captured = snippet;
                removeBtn.Click += (_, _) =>
                {
                    _settings.Snippets.Remove(captured);
                    SaveAndNotify();
                    RenderCategory(_activeCategory);
                };
                Grid.SetColumn(removeBtn, 1);
                row.Children.Add(removeBtn);
                ContentHost.Children.Add(WrapRow(row));
            }
        }

        AddSectionHeader("STORAGE");
        AddInfoRow("AppData", SettingsStore.AppDataDirectory);
        var openBtn = new System.Windows.Controls.Button
        {
            Content = _loc.T("Open file location"),
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0)
        };
        openBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.AppDataDirectory) { UseShellExecute = true });
        };
        ContentHost.Children.Add(openBtn);
    }

    private void RenderKeys()
    {
        AddSectionHeader(_loc.T("Keys").ToUpperInvariant());
        AddInfoRow(_loc.T("Open or close the island"), "Ctrl + Alt + N");
        AddInfoRow(_loc.T("Shelf"), _loc.T("Drop files here"));
        AddInfoRow(_loc.T("Note"), "Ctrl + Enter (Save) · Esc (Cancel)");
    }

    private void RenderAbout()
    {
        AddSectionHeader(_loc.T("About").ToUpperInvariant());
        var card = new Border
        {
            Background = ResBrush("FreeBadgeBgBrush"),
            BorderBrush = ResBrush("FreeBadgeBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 6, 0, 16)
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = FreeEditionEntitlement.Instance.EditionName, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = ResBrush("ClipboardImageAccentBrush") });
        sp.Children.Add(new TextBlock { Text = "All features permanently unlocked. Zero subscriptions, zero trials, zero Store license checks.", FontSize = 12.5, Foreground = ResBrush("FreeBadgeTextBrush"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        card.Child = sp;
        ContentHost.Children.Add(card);

        AddInfoRow("Settings Storage", SettingsStore.SettingsPath);
        var openBtn = new System.Windows.Controls.Button { Content = _loc.T("Open file location"), Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        openBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.AppDataDirectory) { UseShellExecute = true });
        };
        ContentHost.Children.Add(openBtn);
    }

    private void AddSectionHeader(string text)
    {
        ContentHost.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ResBrush("TextSubtleBrush"),
            Margin = new Thickness(0, 14, 0, 8)
        });
    }

    private void AddToggleRow(string title, string subtitle, bool initial, Action<bool> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var cb = new System.Windows.Controls.CheckBox { Style = (Style)System.Windows.Application.Current.FindResource("PillToggleStyle"), IsChecked = initial, VerticalAlignment = VerticalAlignment.Center };
        cb.Checked += (_, _) => onChanged(true);
        cb.Unchecked += (_, _) => onChanged(false);
        Grid.SetColumn(cb, 1);
        grid.Children.Add(cb);
        ContentHost.Children.Add(WrapRow(grid));
    }

    private void AddDropdownRow(string title, string subtitle, IReadOnlyList<string> options, string current, Action<string> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var combo = new System.Windows.Controls.ComboBox
        {
            MinWidth = 170,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var opt in options) combo.Items.Add(opt);
        combo.SelectedItem = options.Contains(current) ? current : options[0];
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string s) onChanged(s);
        };
        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);
        ContentHost.Children.Add(WrapRow(grid));
    }

    private void AddSegmentedRow(string title, string subtitle, string[] options, string current, Action<string> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var pill = new Border
        {
            Background = ResBrush("TileSurfaceBrush"),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var activeBg = ResBrush("WhitePillBgBrush");
        var activeFg = ResBrush("TextInverseBrush");
        var mutedFg = ResBrush("TextMutedBrush");

        void Rebuild()
        {
            sp.Children.Clear();
            foreach (var opt in options)
            {
                bool active = string.Equals(opt, current, StringComparison.OrdinalIgnoreCase);
                var b = new System.Windows.Controls.Button
                {
                    Content = opt,
                    Background = active ? activeBg : Brushes.Transparent,
                    Foreground = active ? activeFg : mutedFg,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(12, 5, 12, 5),
                    FontSize = 12,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                b.Click += (_, _) =>
                {
                    current = opt;
                    onChanged(opt);
                    Rebuild();
                };
                sp.Children.Add(b);
            }
        }
        Rebuild();
        pill.Child = sp;
        Grid.SetColumn(pill, 1);
        grid.Children.Add(pill);
        ContentHost.Children.Add(WrapRow(grid));
    }

    private void AddSliderRow(string title, string subtitle, int min, int max, int current, Action<int> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var valTxt = new TextBlock { Text = current.ToString(), Width = 38, Foreground = ResBrush("TextPrimaryBrush"), FontFamily = (FontFamily)System.Windows.Application.Current.FindResource("ActiveMonoFont"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(current, min, max), Width = 140, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, _) =>
        {
            int v = (int)slider.Value;
            valTxt.Text = v.ToString();
            onChanged(v);
        };
        panel.Children.Add(slider);
        panel.Children.Add(valTxt);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        ContentHost.Children.Add(WrapRow(grid));
    }

    private void AddTextInputRow(string title, string subtitle, string current, string actionLabel, Action<string> onSave, double inputWidth = 170)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var tb = CreateStyledTextBox(current, inputWidth);
        var saveBtn = new System.Windows.Controls.Button
        {
            Content = actionLabel,
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        saveBtn.Click += (_, _) => onSave(tb.Text ?? string.Empty);
        panel.Children.Add(tb);
        panel.Children.Add(saveBtn);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        ContentHost.Children.Add(WrapRow(grid));
    }

    private static System.Windows.Controls.TextBox CreateStyledTextBox(string initial, double width) => new()
    {
        Text = initial,
        Width = width,
        Padding = new Thickness(10, 6, 10, 6),
        Background = ResBrush("ComboBgBrush"),
        Foreground = ResBrush("TextPrimaryBrush"),
        BorderBrush = ResBrush("DividerBrush"),
        BorderThickness = new Thickness(1),
        CaretBrush = ResBrush("ActiveAccentBrush"),
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void AddInfoRow(string title, string subtitle) => ContentHost.Children.Add(WrapRow(CreateSettingRowGrid(title, subtitle)));

    private static Grid CreateSettingRowGrid(string title, string subtitle)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
        left.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = ResBrush("TextPrimaryBrush") });
        left.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = ResBrush("TextSubtitleBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        grid.Children.Add(left);
        return grid;
    }

    private static Border WrapRow(UIElement child) => new()
    {
        BorderBrush = ResBrush("SurfaceSubtleBorderBrush"),
        BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(0, 14, 0, 14),
        Child = child
    };

    private void SaveAndNotify()
    {
        SettingsStore.Save(_settings);
        _onSettingsChanged();
    }
}
