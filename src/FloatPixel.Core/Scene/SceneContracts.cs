namespace FloatPixel.Core.Scene;

/// <summary>
/// Source-level UI and scene contracts recovered from the original NotchPixel.dll
/// (NotchPixel.Scene.*, NotchPixel.Configuration.*) and FloatPixel.Core.dll metadata.
/// </summary>
public enum IslandPosition
{
    Center,
    Left,
    Right,
    LeftEdge,
    RightEdge
}

public enum IslandShape
{
    Island,
    Notch
}

public enum AppBehaviour
{
    Normal,
    Slim,
    Hide,
    Game
}

public enum IslandMode
{
    Idle,
    Compact,
    Expanded,
    Slim,
    Hud,
    Overlay,
    Hidden
}

public enum CardPanel
{
    Media,
    Shelf,
    Clipboard,
    Widgets,
    Call,
    Tiles,
    Phone,
    Controls,
    Launcher,
    Notifications,
    Web,
    Chat,
    Agents,
    Deck,
    Settings
}

public enum HudKind
{
    Volume,
    Brightness,
    Charging,
    Unplugged,
    LowBattery,
    DeviceConnected,
    DeviceDisconnected,
    Notification,
    Welcome,
    TimerDone,
    Copied,
    MicMuted,
    MicLive,
    DownloadDone,
    Color,
    Reminder,
    LockKey
}

public enum LiveActivity
{
    None,
    Download,
    Export,
    Call,
    Recording,
    Agent
}

public enum ControlTileKind
{
    WiFi,
    Bluetooth,
    NightLight,
    Focus,
    Mute,
    Battery,
    Output,
    Microphone,
    Input
}

public enum WidgetTileKind
{
    None,
    Date,
    Timer,
    Weather,
    Stats,
    Clock,
    Todo,
    Photos,
    Battery,
    DayClock,
    Note,
    Countdown,
    Calculator,
    Currency,
    Website,
    Ping,
    PlayTime,
    ScreenTime,
    Air,
    Sun,
    Progress,
    AnalogClock,
    PlainWeather,
    MusicCover,
    MusicRecord,
    Text,
    All
}

public enum IdleFaceKind
{
    Empty,
    Time,
    Date,
    Weather,
    TimeWeather,
    Battery,
    Computer,
    NextEvent,
    Pet
}

public enum MotionPacing
{
    None,
    Slow,
    EveryFrame
}

public enum ClipFilter
{
    All,
    Text,
    Images,
    Links,
    Files,
    Pinned,
    Snippets
}

public enum LucideIcon
{
    Music,
    Folder,
    Clipboard,
    LayoutGrid,
    Sliders,
    Smartphone,
    Mouse,
    Mic,
    MicOff,
    Globe,
    Settings,
    Play,
    Pause,
    SkipBack,
    SkipForward,
    Volume,
    Volume1,
    VolumeX,
    Sun,
    Wifi,
    WifiOff,
    Bluetooth,
    Moon,
    Bell,
    BellOff,
    Battery,
    BatteryCharging,
    Headphones,
    Phone,
    Video,
    Camera,
    Monitor,
    Gamepad,
    Keyboard,
    Info,
    Terminal,
    X,
    Check,
    Plus,
    Upload,
    Download,
    Copy,
    Pin,
    File,
    Image,
    Trash,
    Refresh,
    Scissors,
    Record,
    Message,
    Calendar,
    Clock,
    Timer,
    CloudSun,
    Cpu,
    Zap,
    Eye,
    ExternalLink,
    ArrowLeft,
    ArrowRight,
    Search,
    Lock,
    Power,
    ChevronRight,
    ChevronDown,
    Type,
    PanelBottom,
    Calculator,
    Pencil,
    ListChecks
}

/// <summary>
/// Centralized layout & timing parameters matching the original NotchPixel motion curves.
/// </summary>
public static class MotionSpec
{
    public const double CompactWidth = 216.0;
    public const double CompactHeight = 36.0;
    public const double CompactCornerRadius = 18.0;

    public const double SlimWidth = 188.0;
    public const double SlimHeight = 10.0;
    public const double SlimCornerRadius = 5.0;

    public const double HudWidth = 256.0;
    public const double HudHeight = 36.0;
    public const double NotifyHudWidth = 342.0;
    public const double NotifyHudHeight = 52.0;
    public const double NotifyHudCornerRadius = 18.0;

    public const double ExpandedWidth = 544.0;
    public const double ExpandedHeight = 288.0;
    public const double ExpandedCornerRadius = 24.0;

    public const int ExpandFastMs = 180;
    public const int ExpandNormalMs = 260;
    public const int ExpandSlowMs = 360;
    public const int TabSlideDurationMs = 150;
    public const double TabSlideOffsetDip = 16.0;
    public const int HoverCloseDelayMs = 350;
    public const int VisualizerIntervalMs = 85;
    public const int HudHoldMs = 2200;

    public static int GetExpandDurationMs(string? animationSpeed) =>
        (animationSpeed ?? "normal").ToLowerInvariant() switch
        {
            "fast" => ExpandFastMs,
            "slow" => ExpandSlowMs,
            _ => ExpandNormalMs
        };

    public static int GetCollapseDurationMs(string? animationSpeed) =>
        Math.Max(140, GetExpandDurationMs(animationSpeed) - 40);
}
