using System.Text.Json;
using System.Text.Json.Serialization;

namespace FloatPixel.Core.Settings;

public sealed class WebPinItem
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string AccentHex { get; set; } = "#27272A";
}

/// <summary>
/// Settings schema compatible with the original NotchPixel settings.json keys,
/// allowing seamless migration of existing user preferences.
/// </summary>
public sealed class NotchSettings
{
    public bool SlimWhenCovered { get; set; } = true;
    public bool HideInFullscreen { get; set; } = false;
    public bool HideFromCaptures { get; set; } = false;
    public bool ReplaceVolumeFlyout { get; set; } = true;
    public bool ShowVolumeHud { get; set; } = true;
    public bool ShowBrightnessHud { get; set; } = true;
    public bool ShowBatteryHud { get; set; } = true;
    public bool ShowBluetoothHud { get; set; } = true;
    public bool ShowLockKeysHud { get; set; } = true;

    public string Surface { get; set; } = "black";
    public string Accent { get; set; } = "green";
    public int GlassBlur { get; set; } = 50;
    public string Motion { get; set; } = "balanced";
    public string Visualizer { get; set; } = "pixels";
    public string ProgressBar { get; set; } = "wave";
    public string AnimationSpeed { get; set; } = "normal"; // fast | normal | slow
    public bool? ReduceMotion { get; set; } = false;
    public string Position { get; set; } = "Center"; // Left | Center | Right
    public string Shape { get; set; } = "Island";    // Island | Pill
    public int CornerRoundness { get; set; } = 100;
    public int Size { get; set; } = 100;
    public int OpenSize { get; set; } = 100;
    public int TopGapDip { get; set; } = 6;
    public int HoverDelayMs { get; set; } = 150;
    public bool HiddenUntilHover { get; set; } = false;
    public bool AllMonitors { get; set; } = false;

    public string Font { get; set; } = "geist";
    public string TimeFont { get; set; } = "mono";
    public string Language { get; set; } = "auto";
    public string IdleShows { get; set; } = "empty"; // empty | clock | stats
    public string IdlePet { get; set; } = "cat";
    public string IdleText { get; set; } = "Float Pixel";
    public string HoverText { get; set; } = string.Empty;
    public string OpenOn { get; set; } = "last"; // last | music
    public string LastPanel { get; set; } = "Media";

    public bool ShelfEnabled { get; set; } = true;
    public bool CapturesToShelf { get; set; } = true;
    public bool ClipboardEnabled { get; set; } = true;
    public int ClipboardHistorySize { get; set; } = 12;
    public int ClipboardKeepHours { get; set; } = 10;
    public bool ClipboardList { get; set; } = false;
    public List<string> Snippets { get; set; } = new();

    public string WeatherLocation { get; set; } = string.Empty;
    public double? WeatherLatitude { get; set; }
    public double? WeatherLongitude { get; set; }
    public bool WeatherFahrenheit { get; set; } = false;
    public string TimeFormat { get; set; } = "system";
    public bool ShowAmPm { get; set; } = true;
    public bool ShowSeconds { get; set; } = false;
    public bool ShowCompactClock { get; set; } = true;
    public bool CompactShowDate { get; set; } = false;
    public string DateFormat { get; set; } = "ddd, MMM d";
    public bool ShowDateWidget { get; set; } = true;
    public bool ShowTimerWidget { get; set; } = true;
    public bool ShowWeatherWidget { get; set; } = true;
    public bool ShowStatsWidget { get; set; } = true;
    public string WidgetSize { get; set; } = "Balanced";
    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public string NoteText { get; set; } = string.Empty;

    public bool NetworkInBits { get; set; } = false;
    public bool AgentsEnabled { get; set; } = true;
    public bool AgentsNotifyDone { get; set; } = true;
    public List<string> CustomAgents { get; set; } = new();

    public bool GamerOverlay { get; set; } = false;
    public bool OverlayFps { get; set; } = true;
    public bool OverlayCpu { get; set; } = true;
    public bool OverlayGpu { get; set; } = true;
    public bool OverlayRam { get; set; } = true;
    public bool OverlayNetwork { get; set; } = true;
    public bool OverlayClock { get; set; } = true;

    public bool MirrorNotifications { get; set; } = true;
    public bool NotifyShowPreview { get; set; } = true;
    public int NotifyDurationMs { get; set; } = 2600;
    public bool NotifySound { get; set; } = false;
    public int NotifyMaxCount { get; set; } = 30;
    public bool HasShownWelcome { get; set; } = false;
    public string DesktopClockColorHex { get; set; } = "#FFFFFF";

    public string DiscordClientId { get; set; } = string.Empty;
    public string DiscordClientSecret { get; set; } = string.Empty;
    public bool DiscordAutoConnect { get; set; } = false;
    public int DiscordScopeVersion { get; set; } = 2;
    public bool WebPanel { get; set; } = true;
    public List<WebPinItem> WebPins { get; set; } = new();
    public bool ControlsPanel { get; set; } = true;
    public bool LauncherPanel { get; set; } = true;
    public bool DeckPanel { get; set; } = true;
    public int NotifyPort { get; set; } = 47823;
    public bool PhoneShare { get; set; } = true;
    public List<string> LaunchApps { get; set; } = new();

    public bool ObsEnabled { get; set; } = false;
    public int ObsPort { get; set; } = 4455;
    public bool ShowCallActivity { get; set; } = true;
    public bool CameraEnabled { get; set; } = true;

    public bool WallpaperEnabled { get; set; } = false;
    public string WallpaperPath { get; set; } = string.Empty;
    public int WallpaperVolume { get; set; } = 0;
    public int WallpaperDim { get; set; } = 0;

    public bool TaskbarEnabled { get; set; } = false;
    public bool TaskbarAutoHide { get; set; } = false;
    public bool TaskbarShowTray { get; set; } = true;

    public string TwitchChannel { get; set; } = string.Empty;
    public string YouTubeChannel { get; set; } = string.Empty;
    public bool ChatEnabled { get; set; } = false;
    public bool LyricsEnabled { get; set; } = false;
    public bool RunAtStartup { get; set; } = false;

    public string StripPosition { get; set; } = "TopRight";
    public int StripOpacity { get; set; } = 85;
    public bool OverlayUpload { get; set; } = true;
    public bool OverlayFrametime { get; set; } = false;
    public bool BatteryEstimate { get; set; } = true;
    public bool PrivacyIndicator { get; set; } = true;
    public bool WatchDownloads { get; set; } = true;
    public bool DownloadsToShelf { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtraFields { get; set; }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string AppDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FloatPixel");

    public static string SettingsPath => Path.Combine(AppDataDirectory, "settings.json");

    private static string LegacyFreeSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NotchPixelFree",
        "settings.json");

    private static string LegacyStoreSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Packages",
        "KOREINDUSTRIES.NotchPixel_qgfctd1hmk5vm",
        "LocalCache",
        "Roaming",
        "NotchPixel",
        "settings.json");

    public static NotchSettings Load()
    {
        Directory.CreateDirectory(AppDataDirectory);

        string? sourcePath = null;
        if (File.Exists(SettingsPath))
        {
            sourcePath = SettingsPath;
        }
        else if (File.Exists(LegacyFreeSettingsPath))
        {
            sourcePath = LegacyFreeSettingsPath;
        }
        else if (File.Exists(LegacyStoreSettingsPath))
        {
            sourcePath = LegacyStoreSettingsPath;
        }

        if (sourcePath is null)
        {
            var fresh = new NotchSettings();
            EnsureDefaultWebPins(fresh);
            Save(fresh);
            return fresh;
        }

        try
        {
            var json = File.ReadAllText(sourcePath);
            var settings = JsonSerializer.Deserialize<NotchSettings>(json, JsonOptions) ?? new NotchSettings();
            EnsureDefaultWebPins(settings);
            if (sourcePath == LegacyStoreSettingsPath || sourcePath == LegacyFreeSettingsPath)
            {
                Save(settings);
            }
            return settings;
        }
        catch
        {
            var fallback = new NotchSettings();
            EnsureDefaultWebPins(fallback);
            Save(fallback);
            return fallback;
        }
    }

    private static void EnsureDefaultWebPins(NotchSettings settings)
    {
        if (settings.WebPins.Count == 0)
        {
            settings.WebPins =
            [
                new WebPinItem { Name = "YT Music", Url = "https://music.youtube.com", AccentHex = "#2A1218" },
                new WebPinItem { Name = "YouTube", Url = "https://www.youtube.com", AccentHex = "#2B1416" },
                new WebPinItem { Name = "Spotify", Url = "https://open.spotify.com", AccentHex = "#0F291A" }
            ];
        }
        while (settings.LaunchApps.Count < 6)
        {
            settings.LaunchApps.Add(string.Empty);
        }
    }

    public static void Save(NotchSettings settings)
    {
        Directory.CreateDirectory(AppDataDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }
}

public static class ClockFormatter
{
    public static readonly string[] DateFormatOptions =
    [
        "ddd, MMM d",
        "dd MM yy",
        "dd/MM/yy",
        "dd-MM-yy",
        "dd MMM yy",
        "dd/MM/yyyy",
        "dd MMM",
        "MMM d",
        "dd/MM",
        "MM/dd",
        "yyyy-MM-dd"
    ];

    public static readonly string[] TimeFontOptions =
    [
        "mono",
        "ui",
        "pixel",
        "geist",
        "inter",
        "manrope",
        "roboto",
        "quicksand"
    ];

    public static bool Uses24Hour(string? timeFormat, System.Globalization.CultureInfo? culture = null)
    {
        var ci = culture ?? System.Globalization.CultureInfo.CurrentCulture;
        return (timeFormat ?? "system").ToLowerInvariant() switch
        {
            "24h" or "24-hour" => true,
            "12h" or "hour12" or "12-hour" => false,
            _ => !ci.DateTimeFormat.ShortTimePattern.Contains('t')
        };
    }

    public static string FormatTime(DateTime now, NotchSettings settings, System.Globalization.CultureInfo? culture = null)
    {
        var ci = culture ?? System.Globalization.CultureInfo.CurrentCulture;
        bool use24h = Uses24Hour(settings.TimeFormat, ci);
        string pattern = use24h
            ? (settings.ShowSeconds ? "HH:mm:ss" : "HH:mm")
            : (settings.ShowAmPm
                ? (settings.ShowSeconds ? "h:mm:ss tt" : "h:mm tt")
                : (settings.ShowSeconds ? "h:mm:ss" : "h:mm"));
        return now.ToString(pattern, ci);
    }

    public static string FormatDate(DateTime now, NotchSettings settings, System.Globalization.CultureInfo? culture = null)
    {
        var ci = culture ?? System.Globalization.CultureInfo.CurrentCulture;
        string fmt = string.IsNullOrWhiteSpace(settings.DateFormat) ? "ddd, MMM d" : settings.DateFormat;
        try { return now.ToString(fmt, ci); }
        catch { return now.ToString("ddd, MMM d", ci); }
    }

    public static string FormatCompactRight(DateTime now, NotchSettings settings, System.Globalization.CultureInfo? culture = null)
    {
        if (!settings.ShowCompactClock) return string.Empty;
        string time = FormatTime(now, settings, culture);
        return settings.CompactShowDate
            ? $"{FormatDate(now, settings, culture)} · {time}"
            : time;
    }
}
