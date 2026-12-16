using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FloatPixel.Core.Entitlement;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Motion;
using FloatPixel.Core.Scene;
using FloatPixel.Core.Settings;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.Windows.Shapes.Path;

namespace FloatPixel;

public partial class SettingsWindow : Window
{
    private readonly NotchSettings _settings;
    private readonly LocalizationService _loc;
    private readonly Action _onSettingsChanged;
    private readonly Func<Task<string>>? _onConnectObs;
    private readonly Action<bool>? _onStartupToggle;
    private readonly Action? _onTestNotification;
    private readonly DispatcherTimer _previewClockTimer;
    private readonly DispatcherTimer _previewHudTimer;
    private readonly SpringChannel _previewMorphSpring = new(0.0);
    private readonly SpringChannel _previewHudSpring = new(0.0);
    private string _activeCategory = "General";
    private string _previewMode = "compact"; // compact | expanded | slim
    private bool _previewRenderActive;
    private bool _isLoading;
    private bool _isPreviewHovered;
    private long _lastPreviewTicks;
    private double _previewVizPhase;
    private StackPanel? _currentSectionCardPanel;
    private System.Windows.Controls.TextBox? _idleTextBox;
    private System.Windows.Controls.TextBox? _hoverTextBox;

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
        string? initialCategory = null,
        Action? onTestNotification = null)
    {
        InitializeComponent();
        _settings = settings;
        _loc = loc;
        _onSettingsChanged = onSettingsChanged;
        _onConnectObs = onConnectObs;
        _onStartupToggle = onStartupToggle;
        _onTestNotification = onTestNotification;

        if (!string.IsNullOrWhiteSpace(initialCategory) &&
            Categories.Contains(initialCategory, StringComparer.Ordinal))
        {
            _activeCategory = initialCategory;
        }

        Title = _loc.T("Float Pixel settings");
        BuildSidebar();
        RenderCategory(_activeCategory);
        LoadControlsFromSettings();
        UpdateLivePreview(snapMorph: true);

        _previewClockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _previewClockTimer.Tick += (_, _) => UpdatePreviewClockAndViz();
        _previewClockTimer.Start();

        _previewHudTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.NotifyDurationMs, 1200, 6000)) };
        _previewHudTimer.Tick += (_, _) =>
        {
            _previewHudTimer.Stop();
            if (_settings.ReduceMotion ?? false)
            {
                _previewHudSpring.Snap(0.0);
                RenderPreviewMorphFrame();
            }
            else
            {
                _previewHudSpring.Target = 0.0;
                EnsurePreviewRenderLoop();
            }
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        _previewClockTimer.Stop();
        _previewHudTimer.Stop();
        if (_previewRenderActive)
        {
            _previewRenderActive = false;
            CompositionTarget.Rendering -= OnPreviewRenderFrame;
        }
        base.OnClosed(e);
    }

    public void SelectCategory(string category)
    {
        if (!Categories.Contains(category, StringComparer.Ordinal)) return;
        _activeCategory = category;
        BuildSidebar();
        RenderCategory(category);
    }

    private static Brush ResBrush(string key) => (Brush)System.Windows.Application.Current.FindResource(key);

    private static CornerRadius ResCornerRadius(string key) => (CornerRadius)System.Windows.Application.Current.FindResource(key);

    private static string GetCategoryIconKey(string category) => category switch
    {
        "General" => "Lucide_Sliders",
        "Accessibility" => "Lucide_Eye",
        "Appearance" => "Lucide_Palette",
        "Island" => "Lucide_Pill",
        "Taskbar" => "Lucide_LayoutGrid",
        "Panels" => "Lucide_AppsGrid",
        "Widgets" => "Lucide_Clock",
        "Wallpaper" => "Lucide_Image",
        "Calls" => "Lucide_Mic",
        "Streaming" => "Lucide_Record",
        "Gaming" => "Lucide_Gamepad",
        "AI agents" => "Lucide_Sparkles",
        "Tools" => "Lucide_Wrench",
        "Keys" => "Lucide_Keyboard",
        "About" => "Lucide_Info",
        _ => "Lucide_Settings"
    };

    private void BuildSidebar()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            SidebarList.Items.Clear();
            var query = SearchBox?.Text?.Trim() ?? string.Empty;

            var activeFg = ResBrush("TextPrimaryBrush");
            var mutedFg = ResBrush("TextMutedBrush");
            var iconStyle = (Style)System.Windows.Application.Current.FindResource("LucideIconStyle");

            ListBoxItem? selectedItem = null;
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

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var icon = new Path
                {
                    Style = iconStyle,
                    Width = 14,
                    Height = 14,
                    Stroke = active ? activeFg : mutedFg,
                    Data = TryFindResource(GetCategoryIconKey(cat)) as Geometry
                           ?? System.Windows.Application.Current.TryFindResource(GetCategoryIconKey(cat)) as Geometry,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(icon);

                var label = new TextBlock
                {
                    Text = translated,
                    FontSize = 13,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = active ? activeFg : mutedFg,
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(label, 1);
                row.Children.Add(label);

                var item = new ListBoxItem
                {
                    Tag = cat,
                    Content = row
                };
                SidebarList.Items.Add(item);
                if (active)
                {
                    selectedItem = item;
                }
            }

            if (selectedItem is not null)
            {
                SidebarList.SelectedItem = selectedItem;
            }

            bool hasResults = SidebarList.Items.Count > 0;
            SidebarList.Visibility = hasResults ? Visibility.Visible : Visibility.Collapsed;
            SidebarNoResultsCard.Visibility = hasResults ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _isLoading = prevLoading;
        }
    }

    private void SidebarList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        if (SidebarList.SelectedItem is ListBoxItem item && item.Tag is string cat)
        {
            if (string.Equals(cat, _activeCategory, StringComparison.Ordinal)) return;
            _activeCategory = cat;
            BuildSidebar();
            RenderCategory(cat);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool hasText = !string.IsNullOrEmpty(SearchBox.Text);
        if (SearchPlaceholder is not null)
        {
            SearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        }
        if (ClearSearchBtn is not null)
        {
            ClearSearchBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        }
        BuildSidebar();
    }

    private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
    }

    private void LoadControlsFromSettings()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            if (_idleTextBox is not null)
            {
                _idleTextBox.Text = _settings.IdleText ?? "Float Pixel";
            }
            if (_hoverTextBox is not null)
            {
                _hoverTextBox.Text = _settings.HoverText ?? string.Empty;
            }
        }
        finally
        {
            _isLoading = prevLoading;
        }
    }

    private void RenderCategory(string category)
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            ContentHost.Children.Clear();
            _currentSectionCardPanel = null;
            _idleTextBox = null;
            _hoverTextBox = null;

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

            ContentScrollViewer?.ScrollToTop();
        }
        finally
        {
            _isLoading = prevLoading;
        }

        LoadControlsFromSettings();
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

        _idleTextBox = AddTextInputRow(
            _loc.T("Resting capsule text"),
            _loc.T("Text shown on the minimized capsule when idle."),
            _settings.IdleText,
            _loc.T("Done"),
            val =>
            {
                _settings.IdleText = val.Trim();
                SaveAndNotify();
            },
            liveUpdate: true,
            onLiveChange: val =>
            {
                _settings.IdleText = val;
                SaveAndNotify();
            });

        _hoverTextBox = AddTextInputRow(
            _loc.T("Hover text (minimized)"),
            _loc.T("Custom text displayed when hovering the minimized capsule."),
            _settings.HoverText,
            _loc.T("Done"),
            val =>
            {
                _settings.HoverText = val.Trim();
                SaveAndNotify();
            },
            liveUpdate: true,
            onLiveChange: val =>
            {
                _settings.HoverText = val;
                SaveAndNotify();
            });

        AddDropdownRow(_loc.T("Font"), _loc.T("Typeface from recovered package assets."), ["geist", "inter", "manrope", "notosans", "nunito", "roboto", "quicksand"], _settings.Font, v => { _settings.Font = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Surface"), _loc.T("Choose the island surface tone."), ["black", "glass", "graphite"], _settings.Surface, v => { _settings.Surface = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Glass opacity"), _loc.T("Translucency when Surface is set to glass."), 10, 95, _settings.GlassBlur, v => { _settings.GlassBlur = v; SaveAndNotify(); });
        AddAccentSwatchRow(_loc.T("Accent"), _loc.T("Accent indicator color for active tabs and progress."), _settings.Accent, v => { _settings.Accent = v; SaveAndNotify(); });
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
        AddDateTimeSettingsSection();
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

        AddSectionHeader(_loc.T("Notifications").ToUpperInvariant());
        AddToggleRow(_loc.T("Mirror Windows notifications"), _loc.T("Mirror system toast notifications to the Notifications panel and island HUD."), _settings.MirrorNotifications, v => { _settings.MirrorNotifications = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Show notification preview"), _loc.T("Show message body text on the island HUD banner and Notifications panel cards."), _settings.NotifyShowPreview, v => { _settings.NotifyShowPreview = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Notification sound"), _loc.T("Play a subtle system chime when a new notification arrives."), _settings.NotifySound, v => { _settings.NotifySound = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Notification time"), _loc.T("How long a new notification shows on the closed island before it goes."), 1200, 6000, _settings.NotifyDurationMs, v => { _settings.NotifyDurationMs = v; SaveAndNotify(); }, tickFrequency: 200, formatValue: v => $"{v / 1000.0:0.0}s");
        AddSliderRow(_loc.T("History limit"), _loc.T("Maximum number of notifications retained in the Notifications panel."), 10, 100, _settings.NotifyMaxCount, v => { _settings.NotifyMaxCount = v; SaveAndNotify(); }, tickFrequency: 5);

        var testRow = CreateSettingRowGrid(_loc.T("Test notification"), _loc.T("Preview a notification banner on the island HUD and in the Notifications panel."));
        var testBtn = new System.Windows.Controls.Button
        {
            Content = _loc.T("Test notification"),
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            VerticalAlignment = VerticalAlignment.Center
        };
        testBtn.Click += (_, _) =>
        {
            _onTestNotification?.Invoke();
            TriggerPreviewNotificationHud();
        };
        Grid.SetColumn(testBtn, 1);
        testRow.Children.Add(testBtn);
        AddSettingRow(testRow);
    }

    private void RenderWidgets()
    {
        AddSectionHeader(_loc.T("Widgets").ToUpperInvariant());
        AddToggleRow(_loc.T("Date"), _loc.T("Show the 7-day calendar strip."), _settings.ShowDateWidget, v => { _settings.ShowDateWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Focus timer"), _loc.T("A Pomodoro timer you start on the island"), _settings.ShowTimerWidget, v => { _settings.ShowTimerWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Weather"), _loc.T("Live local weather via Open-Meteo."), _settings.ShowWeatherWidget, v => { _settings.ShowWeatherWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Stats"), _loc.T("Live CPU, GPU, RAM, and network sparklines."), _settings.ShowStatsWidget, v => { _settings.ShowStatsWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Fahrenheit"), _loc.T("Show temperatures in °F instead of °C."), _settings.WeatherFahrenheit, v => { _settings.WeatherFahrenheit = v; SaveAndNotify(); });
        AddDateTimeSettingsSection();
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
        AddSettingRow(pickerGrid);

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
            AddSettingRow(obsRow);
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
        AddSettingRow(addRow);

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
                AddSettingRow(row);
            }
        }

        AddSectionHeader("STORAGE");
        AddInfoRow("AppData", SettingsStore.AppDataDirectory);
        var openBtn = new System.Windows.Controls.Button
        {
            Content = _loc.T("Open file location"),
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        openBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.AppDataDirectory) { UseShellExecute = true });
        };
        ContentHost.Children.Add(openBtn);
        _currentSectionCardPanel = null;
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
            CornerRadius = ResCornerRadius("RadiusCard"),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 2, 0, 12)
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = FreeEditionEntitlement.Instance.EditionName, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = ResBrush("ClipboardImageAccentBrush") });
        sp.Children.Add(new TextBlock { Text = "All features permanently unlocked. Zero subscriptions, zero trials, zero Store license checks.", FontSize = 12.5, Foreground = ResBrush("FreeBadgeTextBrush"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        card.Child = sp;
        ContentHost.Children.Add(card);
        _currentSectionCardPanel = null;

        AddInfoRow("Settings Storage", SettingsStore.SettingsPath);
        var openBtn = new System.Windows.Controls.Button { Content = _loc.T("Open file location"), Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        openBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.AppDataDirectory) { UseShellExecute = true });
        };
        ContentHost.Children.Add(openBtn);
        _currentSectionCardPanel = null;
    }

    private void AddSectionHeader(string text)
    {
        ContentHost.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ResBrush("TextSubtleBrush"),
            Margin = new Thickness(4, 14, 0, 8)
        });
        _currentSectionCardPanel = null;
    }

    private void AddToggleRow(string title, string subtitle, bool initial, Action<bool> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var cb = new System.Windows.Controls.CheckBox
        {
            Style = (Style)System.Windows.Application.Current.FindResource("PillToggleStyle"),
            IsChecked = initial,
            VerticalAlignment = VerticalAlignment.Center
        };
        cb.Checked += (_, _) =>
        {
            if (_isLoading) return;
            onChanged(true);
        };
        cb.Unchecked += (_, _) =>
        {
            if (_isLoading) return;
            onChanged(false);
        };
        Grid.SetColumn(cb, 1);
        grid.Children.Add(cb);
        AddSettingRow(grid);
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
            if (_isLoading) return;
            if (combo.SelectedItem is string s) onChanged(s);
        };
        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);
        AddSettingRow(grid);
    }

    private void AddAccentSwatchRow(string title, string subtitle, string current, Action<string> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var swatches = new (string Key, string ResourceKey)[]
        {
            ("green", "AccentGreenBrush"),
            ("white", "AccentWhiteBrush"),
            ("blue", "AccentBlueBrush"),
            ("purple", "AccentPurpleBrush"),
            ("pink", "AccentPinkBrush"),
            ("orange", "AccentOrangeBrush"),
            ("teal", "AccentTealBrush")
        };

        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var circleStyle = (Style)System.Windows.Application.Current.FindResource("CircleActionBtnStyle");
        var whiteBrush = ResBrush("WhitePillBgBrush");

        void Rebuild()
        {
            panel.Children.Clear();
            foreach (var (key, resKey) in swatches)
            {
                bool active = string.Equals(key, current, StringComparison.OrdinalIgnoreCase);
                var dotBrush = ResBrush(resKey);
                var btn = new System.Windows.Controls.Button
                {
                    Style = circleStyle,
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(4, 0, 0, 0),
                    Background = dotBrush,
                    BorderBrush = active ? whiteBrush : new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                    BorderThickness = new Thickness(active ? 2 : 1),
                    ToolTip = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(key),
                    Content = active
                        ? new System.Windows.Shapes.Ellipse
                        {
                            Width = 6,
                            Height = 6,
                            Fill = key == "white" ? ResBrush("TextInverseBrush") : ResBrush("TextPrimaryBrush")
                        }
                        : null
                };
                var captured = key;
                btn.Click += (_, _) =>
                {
                    if (_isLoading) return;
                    current = captured;
                    onChanged(captured);
                    Rebuild();
                };
                panel.Children.Add(btn);
            }
        }

        Rebuild();
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        AddSettingRow(grid);
    }

    private void AddSegmentedRow(string title, string subtitle, string[] options, string current, Action<string> onChanged)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var pill = new Border
        {
            Background = ResBrush("SliderTrackBrush"),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = ResCornerRadius("RadiusPill"),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var pillStyle = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle");
        var whitePillStyle = (Style)System.Windows.Application.Current.FindResource("WhitePillBtnStyle");

        void Rebuild()
        {
            sp.Children.Clear();
            foreach (var opt in options)
            {
                bool active = string.Equals(opt, current, StringComparison.OrdinalIgnoreCase);
                var b = new System.Windows.Controls.Button
                {
                    Content = opt,
                    Style = active ? whitePillStyle : pillStyle,
                    Background = active ? ResBrush("WhitePillBgBrush") : Brushes.Transparent,
                    Foreground = active ? ResBrush("TextInverseBrush") : ResBrush("TextMutedBrush"),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(12, 5, 12, 5),
                    FontSize = 12,
                    Margin = new Thickness(1, 0, 1, 0)
                };
                b.Click += (_, _) =>
                {
                    if (_isLoading) return;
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
        AddSettingRow(grid);
    }

    private void AddSliderRow(string title, string subtitle, int min, int max, int current, Action<int> onChanged, int tickFrequency = 1, Func<int, string>? formatValue = null)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string Format(int v) => formatValue is not null ? formatValue(v) : v.ToString();
        int initialVal = Math.Clamp(current, min, max);
        var valTxt = new TextBlock
        {
            Text = Format(initialVal),
            MinWidth = 44,
            TextAlignment = TextAlignment.Right,
            Foreground = ResBrush("TextPrimaryBrush"),
            FontFamily = (FontFamily)System.Windows.Application.Current.FindResource("ActiveMonoFont"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        var slider = new Slider
        {
            Style = (Style)System.Windows.Application.Current.FindResource("PillSliderStyle"),
            Minimum = min,
            Maximum = max,
            Value = initialVal,
            Width = 148,
            IsSnapToTickEnabled = true,
            TickFrequency = tickFrequency,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.ValueChanged += (_, _) =>
        {
            int v = (int)Math.Round(slider.Value);
            valTxt.Text = Format(v);
            if (_isLoading) return;
            onChanged(v);
        };
        panel.Children.Add(slider);
        panel.Children.Add(valTxt);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        AddSettingRow(grid);
    }

    private System.Windows.Controls.TextBox AddTextInputRow(
        string title,
        string subtitle,
        string current,
        string actionLabel,
        Action<string> onSave,
        double inputWidth = 170,
        bool liveUpdate = false,
        Action<string>? onLiveChange = null)
    {
        var grid = CreateSettingRowGrid(title, subtitle);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var tb = CreateStyledTextBox(current, inputWidth);
        if (liveUpdate && onLiveChange is not null)
        {
            tb.TextChanged += (_, _) =>
            {
                if (_isLoading) return;
                onLiveChange(tb.Text ?? string.Empty);
            };
        }
        var saveBtn = new System.Windows.Controls.Button
        {
            Content = actionLabel,
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        saveBtn.Click += (_, _) =>
        {
            if (_isLoading) return;
            onSave(tb.Text ?? string.Empty);
        };
        panel.Children.Add(tb);
        panel.Children.Add(saveBtn);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        AddSettingRow(grid);
        return tb;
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

    private void AddInfoRow(string title, string subtitle) => AddSettingRow(CreateSettingRowGrid(title, subtitle));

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

    private void AddSettingRow(UIElement child)
    {
        if (_currentSectionCardPanel is null)
        {
            _currentSectionCardPanel = new StackPanel();
            var card = new Border
            {
                Background = ResBrush("CardSurfaceBrush"),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = ResCornerRadius("RadiusCard"),
                Padding = new Thickness(16, 4, 16, 4),
                Margin = new Thickness(0, 0, 0, 10),
                Child = _currentSectionCardPanel
            };
            ContentHost.Children.Add(card);
        }
        else if (_currentSectionCardPanel.Children.Count > 0)
        {
            _currentSectionCardPanel.Children.Add(new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF))
            });
        }

        _currentSectionCardPanel.Children.Add(new Border
        {
            Padding = new Thickness(0, 12, 0, 12),
            Child = child
        });
    }

    private void AddDateTimeSettingsSection()
    {
        AddSectionHeader(_loc.T("Date & Time").ToUpperInvariant());
        AddSegmentedRow(_loc.T("Time format"), _loc.T("System, 12-hour, or 24-hour clock."), ["system", "12h", "24h"], _settings.TimeFormat, v => { _settings.TimeFormat = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Show AM / PM"), _loc.T("Display AM/PM indicator next to 12-hour times."), _settings.ShowAmPm, v => { _settings.ShowAmPm = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Show seconds"), _loc.T("Include live seconds in the island and taskbar clocks."), _settings.ShowSeconds, v => { _settings.ShowSeconds = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Show clock in capsule"), _loc.T("Show the live time on the right side of the minimized pill."), _settings.ShowCompactClock, v => { _settings.ShowCompactClock = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Show date in capsule"), _loc.T("Show formatted date beside the clock in the minimized pill."), _settings.CompactShowDate, v => { _settings.CompactShowDate = v; SaveAndNotify(); });
        AddDropdownRow(_loc.T("Date format"), _loc.T("Date display format used across the capsule, Widgets, and taskbar."), ClockFormatter.DateFormatOptions, _settings.DateFormat, v => { _settings.DateFormat = v; SaveAndNotify(); });
    }

    private void PreviewShell_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isPreviewHovered = true;
        UpdateLivePreview(snapMorph: true);
    }

    private void PreviewShell_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isPreviewHovered = false;
        UpdateLivePreview(snapMorph: true);
    }

    private void PreviewModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string mode)
        {
            _previewMode = mode;
            UpdateLivePreview(snapMorph: _settings.ReduceMotion ?? false);
        }
    }

    private void UpdateLivePreview(bool snapMorph = false)
    {
        StylePreviewModePill(PreviewModeCompactBtn, _previewMode == "compact");
        StylePreviewModePill(PreviewModeExpandedBtn, _previewMode == "expanded");
        StylePreviewModePill(PreviewModeSlimBtn, _previewMode == "slim");

        bool isNotch = string.Equals(_settings.Shape, "Notch", StringComparison.OrdinalIgnoreCase);
        PreviewHalo.HorizontalAlignment = _settings.Position switch
        {
            nameof(IslandPosition.Left) => System.Windows.HorizontalAlignment.Left,
            nameof(IslandPosition.Right) => System.Windows.HorizontalAlignment.Right,
            _ => System.Windows.HorizontalAlignment.Center
        };
        double topGap = (_previewMode == "slim" || isNotch) ? 0 : Math.Clamp(_settings.TopGapDip, 0, 14);
        double sideMargin = _settings.Position is nameof(IslandPosition.Left) or nameof(IslandPosition.Right) ? 16 : 0;
        PreviewHalo.Margin = new Thickness(sideMargin, topGap, sideMargin, 0);
        PreviewHalo.Padding = isNotch ? new Thickness(3, 0, 3, 3) : new Thickness(3);
        PreviewShell.BorderThickness = isNotch ? new Thickness(1, 0, 1, 1) : new Thickness(1);

        string surfaceKey = (_settings.Surface ?? "black").ToLowerInvariant();
        if (surfaceKey == "glass")
        {
            int blur = Math.Clamp(_settings.GlassBlur, 10, 95);
            byte alpha = (byte)Math.Clamp((int)Math.Round(130 + (100 - blur) * 1.1), 130, 235);
            var glass = new SolidColorBrush(Color.FromArgb(alpha, 18, 18, 22));
            glass.Freeze();
            var border = new SolidColorBrush(Color.FromArgb(_isPreviewHovered ? (byte)96 : (byte)62, 255, 255, 255));
            border.Freeze();
            PreviewShell.Background = glass;
            PreviewShell.BorderBrush = border;
        }
        else
        {
            string resKey = surfaceKey == "graphite" ? "IslandGraphiteBrush" : "IslandSurfaceBrush";
            PreviewShell.Background = ResBrush(resKey);
            if (_isPreviewHovered)
            {
                var hoverBorder = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
                hoverBorder.Freeze();
                PreviewShell.BorderBrush = hoverBorder;
            }
            else
            {
                PreviewShell.BorderBrush = ResBrush("IslandBorderBrush");
            }
        }

        PreviewHalo.Opacity = (_settings.HiddenUntilHover && _previewMode != "expanded" && !_isPreviewHovered) ? 0.35 : 1.0;

        bool showViz = !string.Equals(_settings.Visualizer, "off", StringComparison.OrdinalIgnoreCase);
        PreviewVizPanel.Visibility = showViz ? Visibility.Visible : Visibility.Collapsed;

        UpdatePreviewClockAndViz();

        string fontLabel = string.IsNullOrWhiteSpace(_settings.Font) ? "geist" : _settings.Font;
        string hoverSuffix = _isPreviewHovered && !string.IsNullOrWhiteSpace(_settings.HoverText)
            ? $" · Hover: \"{_settings.HoverText.Trim()}\""
            : string.Empty;
        PreviewSummaryText.Text = $"Live preview · {_settings.Shape} · {_settings.Surface} · {fontLabel} · {_settings.CornerRoundness}% corners{hoverSuffix}";

        double targetMorph = _previewMode == "expanded" ? 1.0 : (_previewMode == "slim" ? -1.0 : 0.0);
        if (snapMorph || (_settings.ReduceMotion ?? false))
        {
            _previewMorphSpring.Snap(targetMorph);
            RenderPreviewMorphFrame();
        }
        else
        {
            _previewMorphSpring.Target = targetMorph;
            EnsurePreviewRenderLoop();
        }
    }

    private void UpdatePreviewClockAndViz()
    {
        var now = DateTime.Now;
        string clockText = ClockFormatter.FormatCompactRight(now, _settings, CultureInfo.CurrentCulture);
        PreviewRightText.Text = clockText;
        PreviewRightText.Visibility = string.IsNullOrEmpty(clockText) ? Visibility.Collapsed : Visibility.Visible;
        PreviewExpandedClock.Text = ClockFormatter.FormatTime(now, _settings, CultureInfo.CurrentCulture);

        string idleFallback = string.IsNullOrWhiteSpace(_settings.IdleText) ? "Float Pixel" : _settings.IdleText.Trim();
        string normalCenterText = (_settings.IdleShows ?? "empty").ToLowerInvariant() switch
        {
            "clock" => ClockFormatter.FormatDate(now, _settings, CultureInfo.CurrentCulture),
            "weather" => "24° · Clear",
            "stats" => "CPU 14% · RAM 42%",
            "battery" => "88% · Charging",
            _ => idleFallback
        };

        bool showingHoverText = _isPreviewHovered && !string.IsNullOrWhiteSpace(_settings.HoverText);
        PreviewCenterText.Text = showingHoverText ? _settings.HoverText!.Trim() : normalCenterText;
        PreviewCenterText.Foreground = ResBrush(showingHoverText ? "TextPrimaryBrush" : "TextSecondaryBrush");

        PreviewExpandedTitle.Text = normalCenterText;
        PreviewExpandedSub.Text = $"{_settings.TimeFormat} · {ClockFormatter.FormatDate(now, _settings, CultureInfo.CurrentCulture)}";

        var accent = ResBrush("ActiveAccentBrush");
        PreviewAccentBar.Background = accent;
        PreviewHudIcon.Stroke = accent;
        PreviewHudLabel.Text = idleFallback;
        PreviewHudValue.Text = _settings.NotifyShowPreview ? _loc.T("Test notification") : _loc.T("Preview hidden");
        PViz0.Background = accent;
        PViz1.Background = accent;
        PViz2.Background = accent;
        PViz3.Background = accent;
        PViz4.Background = accent;

        if (PreviewVizPanel.Visibility == Visibility.Visible)
        {
            _previewVizPhase += 0.7;
            var scales = new[] { PVizScale0, PVizScale1, PVizScale2, PVizScale3, PVizScale4 };
            for (int i = 0; i < scales.Length; i++)
            {
                double wave = 0.5 + 0.5 * Math.Sin(_previewVizPhase + i * 1.15);
                scales[i].ScaleY = 0.28 + wave * 0.7;
            }
        }

        if (_previewMode == "compact" && _previewMorphSpring.IsSettled(0.01, 0.03))
        {
            RenderPreviewMorphFrame();
        }
    }

    private void StylePreviewModePill(System.Windows.Controls.Button btn, bool active)
    {
        btn.Style = (Style)System.Windows.Application.Current.FindResource(active ? "WhitePillBtnStyle" : "PillBtnStyle");
        btn.Background = ResBrush(active ? "WhitePillBgBrush" : "PillBgBrush");
        btn.Foreground = ResBrush(active ? "TextInverseBrush" : "TextMutedBrush");
    }

    private void EnsurePreviewRenderLoop()
    {
        if (!_previewRenderActive)
        {
            _previewRenderActive = true;
            _lastPreviewTicks = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnPreviewRenderFrame;
        }
    }

    private void OnPreviewRenderFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = _lastPreviewTicks == 0 ? 1.0 / 60.0 : (double)(now - _lastPreviewTicks) / Stopwatch.Frequency;
        _lastPreviewTicks = now;
        dt = Math.Clamp(dt, 0.001, 0.05);

        var spec = SpringSpec.Scaled(SpringPresets.CapsuleMorph, _settings.Motion, _settings.AnimationSpeed);
        var hudSpec = SpringSpec.Scaled(SpringPresets.HudMorph, _settings.Motion, _settings.AnimationSpeed);
        _previewMorphSpring.Step(dt, spec, 0.001, 0.003);
        _previewHudSpring.Step(dt, hudSpec, 0.001, 0.003);
        RenderPreviewMorphFrame();

        if (_previewMorphSpring.IsSettled(0.001, 0.003) && _previewHudSpring.IsSettled(0.001, 0.003))
        {
            _previewRenderActive = false;
            CompositionTarget.Rendering -= OnPreviewRenderFrame;
        }
    }

    private void RenderPreviewMorphFrame()
    {
        double val = _previewMorphSpring.Value;
        double e = Math.Clamp(val, 0.0, 1.0);
        double m = Math.Clamp(-val, 0.0, 1.0);
        double u = Math.Clamp(_previewHudSpring.Value, 0.0, 1.0);

        PreviewCompactView.Measure(new System.Windows.Size(340, 26));
        double normalCompactW = Math.Clamp(Math.Ceiling(PreviewCompactView.DesiredSize.Width) + 22.0, 216.0, 340.0);
        double compactW = normalCompactW + (248.0 - normalCompactW) * u;

        double baseW = compactW + (176.0 - compactW) * m;
        double baseH = 36.0 + (10.0 - 36.0) * m;
        double baseR = 18.0 + (5.0 - 18.0) * m;

        double w = baseW + (366.0 - baseW) * e;
        double h = baseH + (88.0 - baseH) * e;
        double rFactor = Math.Clamp(_settings.CornerRoundness, 0, 100) / 100.0;
        double r = (baseR + (24.0 - baseR) * e) * rFactor;

        bool isNotch = string.Equals(_settings.Shape, "Notch", StringComparison.OrdinalIgnoreCase);
        PreviewShell.Width = Math.Max(12, w);
        PreviewShell.Height = Math.Max(8, h);
        PreviewShell.CornerRadius = isNotch ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        PreviewHalo.CornerRadius = isNotch ? new CornerRadius(0, 0, r + 3, r + 3) : new CornerRadius(r + 3);

        double sPct = _previewMode == "expanded" ? _settings.OpenSize : _settings.Size;
        double s = Math.Clamp(sPct, 75, 150) / 100.0;
        double previewCap = _previewMode == "expanded" ? Math.Min(s, 1.12) : Math.Min(s, 1.25);
        PreviewScaleTransform.ScaleX = previewCap;
        PreviewScaleTransform.ScaleY = previewCap;

        double compactOp = Math.Clamp(1.0 - u / 0.45, 0.0, 1.0) * Math.Clamp(1.0 - e / 0.45, 0.0, 1.0) * Math.Clamp(1.0 - m / 0.55, 0.0, 1.0);
        PreviewCompactView.Opacity = compactOp;
        PreviewCompactView.Visibility = compactOp > 0.01 ? Visibility.Visible : Visibility.Hidden;

        double hudOp = Math.Clamp((u - 0.10) / 0.65, 0.0, 1.0) * Math.Clamp(1.0 - e / 0.45, 0.0, 1.0) * Math.Clamp(1.0 - m / 0.55, 0.0, 1.0);
        PreviewHudView.Opacity = hudOp;
        PreviewHudView.Visibility = hudOp > 0.01 ? Visibility.Visible : Visibility.Hidden;
        double phs = 0.94 + 0.06 * hudOp;
        PreviewHudScale.ScaleX = phs;
        PreviewHudScale.ScaleY = phs;
        PreviewHudTranslate.Y = (1.0 - hudOp) * -4.0;

        double expOp = Math.Clamp((e - 0.10) / 0.68, 0.0, 1.0);
        PreviewExpandedView.Opacity = expOp;
        PreviewExpandedView.Visibility = (expOp > 0.01 || e > 0.01) ? Visibility.Visible : Visibility.Hidden;
    }

    private void TriggerPreviewNotificationHud()
    {
        _previewMode = "compact";
        _previewHudTimer.Stop();
        _previewHudTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.NotifyDurationMs, 1200, 6000));
        _previewHudTimer.Start();
        UpdateLivePreview(snapMorph: _settings.ReduceMotion ?? false);

        if (_settings.ReduceMotion ?? false)
        {
            _previewHudSpring.Snap(1.0);
            RenderPreviewMorphFrame();
            return;
        }

        _previewHudSpring.Target = 1.0;
        EnsurePreviewRenderLoop();

        var swing = new DoubleAnimationUsingKeyFrames();
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(-18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(-10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340))));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(440))));
        PreviewHudIconRotate.BeginAnimation(RotateTransform.AngleProperty, swing, HandoffBehavior.SnapshotAndReplace);

        var pop = new DoubleAnimationUsingKeyFrames();
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.24, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
        PreviewHudIconScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop, HandoffBehavior.SnapshotAndReplace);
        PreviewHudIconScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop, HandoffBehavior.SnapshotAndReplace);
    }

    private void SaveAndNotify()
    {
        if (_isLoading) return;
        SettingsStore.Save(_settings);
        _onSettingsChanged();
        UpdateLivePreview(snapMorph: _settings.ReduceMotion ?? false);
    }
}
