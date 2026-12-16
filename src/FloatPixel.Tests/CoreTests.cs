using FloatPixel.Core.Entitlement;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Motion;
using FloatPixel.Core.Services;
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
}
