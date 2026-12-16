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
}
