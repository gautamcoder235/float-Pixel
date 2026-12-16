using FloatPixel.Core.Entitlement;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Motion;
using FloatPixel.Core.Services;
using FloatPixel.Core.Settings;
using System.Text.Json;
using Xunit;

namespace FloatPixel.Tests;

public class CoreTests
{
    [Fact]
    public void FreeEditionEntitlement_IsPermanentlyFree()
    {
        var e = FreeEditionEntitlement.Instance;
        Assert.True(e.IsPermanentlyFree);
        Assert.False(e.IsTrial);
        Assert.False(e.RequiresPurchase);
        Assert.True(e.IsFeatureUnlocked("anything"));
    }

    [Fact]
    public void SpringChannel_ConvergesAsymmetrically()
    {
        var spring = new SpringChannel(216);
        spring.Target = 544;
        var arrive = SpringSpec.Scaled(SpringPresets.ExpandArrival, "balanced", "normal");

        for (int i = 0; i < 120; i++)
        {
            spring.Step(1.0 / 60.0, arrive);
        }

        Assert.True(spring.IsSettled());
        Assert.Equal(544, spring.Value, precision: 2);

        spring.Target = 216;
        var depart = SpringSpec.Scaled(SpringPresets.CollapseDeparture, "balanced", "fast");
        Assert.True(depart.Stiffness > arrive.Stiffness);

        // Mid-flight interruptibility preserves velocity smoothly without snapping
        spring.Snap(216);
        spring.Target = 544;
        for (int i = 0; i < 6; i++) spring.Step(1.0 / 120.0, arrive);
        double midPos = spring.Value;
        double midVel = spring.Velocity;
        Assert.InRange(midPos, 217, 543);
        Assert.True(midVel > 0);
        spring.Target = 216;
        spring.Step(1.0 / 120.0, depart);
        Assert.True(spring.Value > midPos);           // continues forward briefly due to momentum
        Assert.InRange(spring.Velocity, 0, midVel);   // decelerates smoothly without velocity snap
        for (int i = 0; i < 120; i++) spring.Step(1.0 / 60.0, depart);
        Assert.True(spring.IsSettled());
        Assert.Equal(216, spring.Value, precision: 1);
    }

    [Fact]
    public void DownloadsWatcher_ClassifiesPartialExtensionsAndFormatsRates()
    {
        Assert.True(DownloadsWatcherService.IsTempDownloadFile(@"C:\Users\x\Downloads\file.crdownload"));
        Assert.True(DownloadsWatcherService.IsTempDownloadFile(@"C:\Users\x\Downloads\file.part"));
        Assert.False(DownloadsWatcherService.IsTempDownloadFile(@"C:\Users\x\Downloads\archive.zip"));

        Assert.Equal("Downloading", DownloadsWatcherService.FormatRate(512));
        Assert.Equal("250 KB/s", DownloadsWatcherService.FormatRate(250 * 1024));
        Assert.Equal("2.5 MB/s", DownloadsWatcherService.FormatRate(2.5 * 1024 * 1024));
    }

    [Fact]
    public void InputEventService_DetectsChargingAndLowBatteryWithHysteresis()
    {
        var svc = new InputEventService();
        var (chg0, low0) = svc.PollBatteryEvents(50, true);
        Assert.Null(chg0);
        Assert.False(low0);

        var (chg1, low1) = svc.PollBatteryEvents(49, false);
        Assert.False(chg1);
        Assert.False(low1);

        var (chg2, low2) = svc.PollBatteryEvents(18, false);
        Assert.Null(chg2);
        Assert.True(low2);

        // Should not spam low battery repeatedly while remaining <= 20%
        var (_, low3) = svc.PollBatteryEvents(17, false);
        Assert.False(low3);

        // Resets above 25%
        svc.PollBatteryEvents(30, false);
        var (_, low4) = svc.PollBatteryEvents(19, false);
        Assert.True(low4);
    }

    [Fact]
    public void SystemMetricsService_SamplesRealMetricsAndDwmTiming()
    {
        using var metrics = new SystemMetricsService();
        var s1 = metrics.Sample();
        Thread.Sleep(450);
        var s2 = metrics.Sample();

        Assert.True(s2.TotalRamGb > 0.5);
        Assert.InRange(s2.RamPercent, 0, 100);
        Assert.True(s2.CompositorFps > 0, $"Expected positive DWM compositor FPS, got {s2.CompositorFps}");
        Assert.True(s2.CompositorFrametimeMs > 0);
    }

    [Fact]
    public void LocalizationService_LoadsAll21Languages()
    {
        var loc = new LocalizationService();
        var appAssembly = typeof(App).Assembly;
        Assert.True(loc.AvailableLanguages.Count >= 21);

        foreach (var lang in loc.AvailableLanguages)
        {
            loc.SetLanguage(appAssembly, lang);
            Assert.False(string.IsNullOrWhiteSpace(loc.T("Settings")));
        }
    }

    [Fact]
    public void NotificationService_EnforcesMaxCount_Remove_AndUnreadState()
    {
        var svc = new NotificationService();

        var first = svc.AddNotice("AppA", "Title 1", "Body 1", maxCount: 3);
        var second = svc.AddNotice("AppB", "Title 2", "Body 2", maxCount: 3);
        var third = svc.AddNotice("AppC", "Title 3", "Body 3", maxCount: 3);
        var fourth = svc.AddNotice("AppD", "Title 4", "Body 4", maxCount: 3);

        // Most recent retained first; oldest evicted when exceeding maxCount
        Assert.Equal(3, svc.Items.Count);
        Assert.Equal(3, svc.UnreadCount);
        Assert.DoesNotContain(svc.Items, item => item.Id == first.Id);
        Assert.Equal([fourth.Id, third.Id, second.Id], svc.Items.Select(item => item.Id).ToArray());

        // Remove by id
        Assert.True(svc.Remove(third.Id));
        Assert.False(svc.Remove("missing-id"));
        Assert.Equal(2, svc.Items.Count);
        Assert.Equal(2, svc.UnreadCount);

        // MarkAllRead clears unread count without removing items
        svc.MarkAllRead();
        Assert.Equal(0, svc.UnreadCount);
        Assert.All(svc.Items, item => Assert.True(item.IsRead));

        // TrimToMaxCount trims existing items cleanly
        svc.AddNotice("AppE", "Title 5", "Body 5", maxCount: 10);
        Assert.Equal(1, svc.UnreadCount);
        svc.TrimToMaxCount(1);
        Assert.Single(svc.Items);
        Assert.Equal("AppE", svc.Items[0].AppName);
    }

    [Fact]
    public void NotchSettings_NotificationDefaults_PreserveBackwardCompatibility()
    {
        var deserialized = JsonSerializer.Deserialize<NotchSettings>("""{"MirrorNotifications":false}""");
        Assert.NotNull(deserialized);
        Assert.False(deserialized!.MirrorNotifications);
        Assert.True(deserialized.NotifyShowPreview);
        Assert.Equal(2600, deserialized.NotifyDurationMs);
        Assert.False(deserialized.NotifySound);
        Assert.Equal(30, deserialized.NotifyMaxCount);
    }

    [Fact]
    public void ClockFormatter_RespectsAmPmSecondsAndCompactDate()
    {
        var dt = new DateTime(2026, 4, 15, 16, 7, 9);
        var settings = new NotchSettings
        {
            TimeFormat = "12h",
            ShowAmPm = true,
            ShowSeconds = true,
            CompactShowDate = true,
            DateFormat = "ddd, MMM d"
        };

        string full = ClockFormatter.FormatCompactRight(dt, settings, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("4:07:09", full);
        Assert.Contains("PM", full);
        Assert.Contains("Apr 15", full);

        settings.ShowAmPm = false;
        settings.ShowSeconds = false;
        settings.CompactShowDate = false;
        string minimal = ClockFormatter.FormatCompactRight(dt, settings, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("4:07", minimal);
    }

    [Fact]
    public void AgentMonitorAndAudioMeter_SampleSafelyWithoutThrowing()
    {
        var agents = new AgentMonitorService();
        var active = agents.PollAgents(out var completed);
        Assert.NotNull(active);
        Assert.NotNull(completed);

        using var meter = new AudioMeterService();
        var (peak, left, right) = meter.SampleLevels();
        Assert.InRange(peak, 0f, 1f);
        Assert.InRange(left, 0f, 1f);
        Assert.InRange(right, 0f, 1f);
    }

    [Fact]
    public void NotchSettings_IdleAndHoverTextDefaults_WorkCleanly()
    {
        var defaults = new NotchSettings();
        Assert.Equal("Float Pixel", defaults.IdleText);
        Assert.Equal(string.Empty, defaults.HoverText);
    }

    [Theory]
    [InlineData(16.0, 15.0, "Media", true)]      // exact inside tab 0
    [InlineData(31.5, 15.0, "Media", true)]      // closed right seam of tab 0
    [InlineData(32.5, 15.0, "Web", true)]        // closed left seam of tab 1
    [InlineData(47.0, 15.0, "Web", true)]        // exact center of tab 1
    public void TargetHitArbitrator_ResolvesContiguousTabsAndSeams(double x, double y, string expectedId, bool expectedExact)
    {
        var tabs = new FloatPixel.Core.Interaction.TargetHitBox[]
        {
            new("Media", 0, 0, 32, 30, IsInteractive: true, ZOrder: 0),
            new("Web", 32, 0, 32, 30, IsInteractive: true, ZOrder: 0),
        };

        var decision = FloatPixel.Core.Interaction.TargetHitArbitrator.ResolveBestTarget(x, y, tabs);
        Assert.Equal(expectedId, decision.TargetId);
        Assert.Equal(expectedExact, decision.ExactHit);
    }

    [Fact]
    public void TargetHitArbitrator_RespectsZOrder_Hidden_Ambiguity_AndPaintedClamp()
    {
        var container = new FloatPixel.Core.Interaction.TargetHitBox("IslandShell", 0, 0, 516, 288);
        var expanded = FloatPixel.Core.Interaction.TargetHitArbitrator.ExpandClampedHitBounds(
            new FloatPixel.Core.Interaction.TargetHitBox("CollapseDot", 2, 2, 10, 10),
            padLeft: 7, padTop: 7, padRight: 7, padBottom: 7,
            container);

        Assert.Equal(0, expanded.Left);
        Assert.Equal(0, expanded.Top);
        Assert.Equal(19, expanded.Right);
        Assert.Equal(19, expanded.Bottom);

        // Nested higher-Z child beats parent tile cleanly; disabled child does not steal click
        var nested = new FloatPixel.Core.Interaction.TargetHitBox[]
        {
            new("TileWifi", 0, 0, 110, 64, IsInteractive: true, ZOrder: 0),
            new("WifiChevron", 82, 4, 24, 24, IsInteractive: true, ZOrder: 1),
            new("HiddenBtn", 10, 10, 20, 20, IsInteractive: false, ZOrder: 5)
        };
        Assert.Equal("WifiChevron", FloatPixel.Core.Interaction.TargetHitArbitrator.ResolveBestTarget(90, 14, nested).TargetId);
        Assert.Equal("TileWifi", FloatPixel.Core.Interaction.TargetHitArbitrator.ResolveBestTarget(15, 15, nested).TargetId);

        // Equidistant ambiguity guard returns null rather than guessing
        var close = new FloatPixel.Core.Interaction.TargetHitBox[]
        {
            new("Pin", 0, 0, 20, 20),
            new("Remove", 28, 0, 20, 20)
        };
        var tie = FloatPixel.Core.Interaction.TargetHitArbitrator.ResolveBestTarget(24, 10, close, maxToleranceDip: 6.0, ambiguityMarginDip: 1.5);
        Assert.Null(tie.TargetId);
    }

    [Fact]
    public void InteractionBehavior_NestedChildShield_SuppressesUnintendedParentClick()
    {
        Assert.True(FloatPixel.Helpers.InteractionBehavior.ShouldParentSuppressClick(childOwnedInitialDown: true, eventOriginatedFromParent: true));
        Assert.True(FloatPixel.Helpers.InteractionBehavior.ShouldParentSuppressClick(childOwnedInitialDown: false, eventOriginatedFromParent: false));
        Assert.False(FloatPixel.Helpers.InteractionBehavior.ShouldParentSuppressClick(childOwnedInitialDown: false, eventOriginatedFromParent: true));
    }

    [Fact]
    public void DiscordRpcService_EmptyClientId_SetsActionableErrorAndStaysDisconnected()
    {
        using var discord = new DiscordRpcService();
        var settings = new NotchSettings();
        discord.Connect("   ", string.Empty, settings, userInitiated: true);
        var snap = discord.GetSnapshot();
        Assert.False(snap.Connected);
        Assert.False(snap.InVoice);
        Assert.False(string.IsNullOrWhiteSpace(snap.Error));
    }

    [Fact]
    public void NotificationService_AddNoticeWithAppMetadata_PreservesIconAndAumid()
    {
        var svc = new NotificationService(statePath: null);
        byte[] iconBytes = [0x89, 0x50, 0x4E, 0x47];
        svc.AddNotice("Spotify", "Now Playing", "Track Title", maxCount: 20, appAumid: "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", appIconBytes: iconBytes);
        Assert.Single(svc.Items);
        Assert.Equal("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", svc.Items[0].AppAumid);
        Assert.Equal(iconBytes, svc.Items[0].AppIconBytes);
    }

    [Fact]
    public void NotificationService_SuppressesRepeatedIdenticalToastsAndOldStartupBacklog()
    {
        var svc = new NotificationService(statePath: null);
        var now = new DateTimeOffset(2026, 12, 16, 18, 0, 0, TimeSpan.Zero);

        // Old Action Center toast on first poll is marked silent history (no popup)
        Assert.True(svc.TryAcceptOsToast(10, "NVIDIA App", "New Reward Available", "", now.AddHours(-2), now, out bool oldHistory));
        Assert.True(oldHistory);

        // NVIDIA App re-emitting the exact same toast with a new ID 10 minutes later is suppressed
        Assert.False(svc.TryAcceptOsToast(11, "NVIDIA App", "New Reward Available", "", now.AddMinutes(10), now.AddMinutes(10), out _));

        // Different toast content fires normally
        Assert.True(svc.TryAcceptOsToast(12, "Claude", "Finished", "Done", now.AddMinutes(11), now.AddMinutes(11), out bool newHist));
        Assert.False(newHist);
    }

    [Fact]
    public void ShortcutVisualHelper_KnownAndCustomSites_ProduceSoftOpaqueGradientsWithIcons()
    {
        var ytMusic = FloatPixel.Helpers.ShortcutVisualHelper.ResolveBrandStyle("YT Music", "https://music.youtube.com");
        var youtube = FloatPixel.Helpers.ShortcutVisualHelper.ResolveBrandStyle("YouTube", "https://www.youtube.com");
        var spotify = FloatPixel.Helpers.ShortcutVisualHelper.ResolveBrandStyle("Spotify", "https://open.spotify.com");
        var custom = FloatPixel.Helpers.ShortcutVisualHelper.ResolveBrandStyle("Docs", "https://example.org", "#1E1E26");

        Assert.NotNull(ytMusic.IconGeometry);
        Assert.NotNull(youtube.IconGeometry);
        Assert.NotNull(spotify.IconGeometry);
        Assert.Equal(255, ytMusic.Start.A);
        Assert.InRange(ytMusic.Start.R, 70, 120);
        Assert.True(ytMusic.Start.R > ytMusic.Start.G);
        Assert.InRange(spotify.Start.G, 65, 115);
        Assert.True(spotify.Start.G > spotify.Start.R);
        Assert.Equal(255, custom.Start.A);
        Assert.InRange(Math.Max(custom.Start.R, Math.Max(custom.Start.G, custom.Start.B)), 65, 125);
        Assert.True(ytMusic.Glow.R > 190);
    }

    [Fact]
    public void AgentMonitorService_WebhookAndToolClassification_UpdatesLiveStateAndCounters()
    {
        var svc = new AgentMonitorService();
        bool waitingFired = false;
        svc.AttentionRequested += _ => waitingFired = true;

        Assert.True(svc.IngestWebhookPayload(
            "claude",
            "",
            "{\"session_id\":\"s1\",\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"Edit\",\"cwd\":\"E:\\\\Codes\\\\Demo\",\"tool_input\":{\"file_path\":\"MainWindow.xaml.cs\"}}"));

        var items = svc.PollActiveAgents();
        var item = Assert.Single(items, x => x.SessionId == "Claude:s1");
        Assert.Equal(AgentKind.Claude, item.Kind);
        Assert.Equal(AgentState.Working, item.State);
        Assert.Equal(AgentToolKind.Editing, item.ToolKind);
        Assert.Equal("Editing MainWindow.xaml.cs", item.CurrentAction);
        Assert.Equal(1, item.EditedCount);

        Assert.True(svc.IngestWebhookPayload(
            "claude",
            "",
            "{\"session_id\":\"s1\",\"hook_event_name\":\"PermissionRequest\",\"message\":\"Approve command?\"}"));
        Assert.True(waitingFired);

        // Unlisted custom agent is rejected when allow-list is non-empty
        Assert.False(svc.IngestWebhookPayload("custom", "rogue-bot", "{}", ["my-bot"]));
        Assert.True(svc.IngestWebhookPayload("custom", "my-bot", "{\"event\":\"PreToolUse\",\"tool\":\"Bash\",\"detail\":\"dotnet test\"}", ["my-bot"]));
    }

    [Fact]
    public void NotchSettings_DateFormatWidgetSizeAndTimeFont_RoundTripAndFormat()
    {
        Assert.Contains("dd MM yy", ClockFormatter.DateFormatOptions);
        Assert.Contains("mono", ClockFormatter.TimeFontOptions);
        Assert.Contains("pixel", ClockFormatter.TimeFontOptions);

        var settings = new NotchSettings
        {
            DateFormat = "dd MM yy",
            CompactShowDate = true,
            ShowCompactClock = true,
            WidgetSize = "Large",
            TimeFont = "inter"
        };

        var json = JsonSerializer.Serialize(settings);
        var loaded = JsonSerializer.Deserialize<NotchSettings>(json)!;
        Assert.Equal("dd MM yy", loaded.DateFormat);
        Assert.Equal("Large", loaded.WidgetSize);
        Assert.Equal("inter", loaded.TimeFont);

        var sampleDate = new DateTime(2026, 12, 16, 23, 35, 0);
        Assert.Equal("16 12 26", ClockFormatter.FormatDate(sampleDate, loaded, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void DeckServerService_ParseNotifyPayload_ExtractsAppTitleBodyAndAumid()
    {
        var query = System.Web.HttpUtility.ParseQueryString("app=QueryApp&title=QueryTitle");
        string json = "{\"app\":\"Discord\",\"title\":\"Alex\",\"body\":\"See you at 8!\",\"aumid\":\"com.squirrel.Discord.Discord\"}";
        DeckServerService.ParseNotifyPayload(query, json, out var app, out var title, out var body, out var aumid);

        Assert.Equal("Discord", app);
        Assert.Equal("Alex", title);
        Assert.Equal("See you at 8!", body);
        Assert.Equal("com.squirrel.Discord.Discord", aumid);
    }

    [Fact]
    public void WindowsRadioControlHelper_NightLightCloudStore_TogglesAndReadsStrengthCleanly()
    {
        byte[] offState =
        [
            0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06,
            0xB2, 0xD9, 0x86, 0xD9, 0x06, 0x2A, 0x2B, 0x0E, 0x13, 0x43,
            0x42, 0x01, 0x00, 0xD0, 0x0A, 0x02, 0xC6, 0x14, 0xE2, 0xCF,
            0xCE, 0x91, 0x89, 0x9B, 0xE3, 0xEE, 0x01, 0x00, 0x00, 0x00, 0x00
        ];
        Assert.False(WindowsRadioControlHelper.IsNightLightEnabled(offState));

        byte[] onState = WindowsRadioControlHelper.BuildNightLightStateBytes(offState, enable: true)!;
        Assert.NotNull(onState);
        Assert.Equal(43, onState.Length);
        Assert.Equal(0x15, onState[18]);
        Assert.True(WindowsRadioControlHelper.IsNightLightEnabled(onState));

        byte[] backOff = WindowsRadioControlHelper.BuildNightLightStateBytes(onState, enable: false)!;
        Assert.Equal(41, backOff.Length);
        Assert.Equal(0x13, backOff[18]);
        Assert.False(WindowsRadioControlHelper.IsNightLightEnabled(backOff));

        byte[] sampleSettings =
        [
            0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06,
            0xD6, 0xD9, 0x86, 0xD9, 0x06, 0x2A, 0x2B, 0x0E, 0x21, 0x43,
            0x42, 0x01, 0x00, 0xCA, 0x14, 0x0E, 0x15, 0x00, 0xCA, 0x1E,
            0x0E, 0x07, 0x00, 0xCF, 0x28, 0xA0, 0x2D, 0xCA, 0x32, 0x0E,
            0x13, 0x2E, 0x11, 0x00, 0xCA, 0x3C, 0x0E, 0x06, 0x2E, 0x26,
            0x00, 0x00, 0x00, 0x00, 0x00
        ];
        byte[] warmerSettings = WindowsRadioControlHelper.BuildNightLightSettingsBytes(sampleSettings, 70)!;
        Assert.InRange(WindowsRadioControlHelper.ReadNightLightStrengthPercent(warmerSettings), 68, 72);

        // Consecutive updates must produce strictly monotonic valid 5-byte LEB128 CloudStore timestamps.
        byte[] warmerNext = WindowsRadioControlHelper.BuildNightLightSettingsBytes(warmerSettings, 85)!;
        Assert.NotEqual(warmerSettings[10..15], warmerNext[10..15]);
        Assert.True((warmerNext[10] & 0x80) != 0 && (warmerNext[14] & 0x80) == 0);
    }

    [Fact]
    public void ScreenRecorderService_BuildFfmpegArguments_EnforcesEvenDimensions()
    {
        string args = ScreenRecorderService.BuildFfmpegArguments(100, 50, 1921, 1081, 30, @"C:\Temp\clip.mp4");
        Assert.Contains("-offset_x 100 -offset_y 50 -video_size 1920x1080", args);
        Assert.Contains("-c:v libx264", args);
        Assert.Contains("\"C:\\Temp\\clip.mp4\"", args);
    }

    [Fact]
    public void WindowsRadioControlHelper_FormatBluetoothMacHex_Formats12HexDigits()
    {
        Assert.Equal("3CB0ED398CBC", WindowsRadioControlHelper.FormatBluetoothMacHex(0x3CB0ED398CBCUL));
        Assert.Equal("000011223344", WindowsRadioControlHelper.FormatBluetoothMacHex(0x11223344UL));
    }
}
