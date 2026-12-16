using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using FloatPixel.Core.Settings;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace FloatPixel.Helpers;

public sealed record ShortcutBrandPalette(
    Color Start,
    Color Mid,
    Color End,
    Color Glow,
    Geometry? IconGeometry,
    string Monogram);

public static class ShortcutVisualHelper
{
    private static readonly HttpClient FaviconHttp = new() { Timeout = TimeSpan.FromSeconds(5) };

    private static string FaviconCacheDir => Path.Combine(SettingsStore.AppDataDirectory, "cache", "favicons");

    // Pre-parsed brand vector geometries (24x24 coordinate space)
    private static readonly Geometry YouTubeMusicGeo = Geometry.Parse(
        "M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M12,5.6 A6.4,6.4 0 1,0 12,18.4 A6.4,6.4 0 1,0 12,5.6 Z M10.2,9 L15.8,12 L10.2,15 Z");

    private static readonly Geometry YouTubePlayGeo = Geometry.Parse(
        "M21.6,7.2 A2.6,2.6 0 0,0 19.7,5.3 C18,4.9 12,4.9 12,4.9 C12,4.9 6,4.9 4.3,5.3 A2.6,2.6 0 0,0 2.4,7.2 C2,8.9 2,12 2,12 C2,12 2,15.1 2.4,16.8 A2.6,2.6 0 0,0 4.3,18.7 C6,19.1 12,19.1 12,19.1 C12,19.1 18,19.1 19.7,18.7 A2.6,2.6 0 0,0 21.6,16.8 C22,15.1 22,12 22,12 C22,12 22,8.9 21.6,7.2 Z M9.8,15.1 V8.9 L15.4,12 Z");

    private static readonly Geometry SpotifyWavesGeo = Geometry.Parse(
        "M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M6.8,9.4 C10.4,8.2 14.8,8.5 17.8,10.2 M7.6,12.5 C10.5,11.6 13.9,11.9 16.4,13.3 M8.5,15.4 C10.7,14.8 13.1,15.0 15.0,16.1");

    public static ShortcutBrandPalette ResolveBrandStyle(string name, string urlOrPath, string? hintHex = null)
    {
        string haystack = $"{name} {urlOrPath}".ToLowerInvariant();
        string mono = string.IsNullOrWhiteSpace(name) ? "S" : name.Trim()[..1].ToUpperInvariant();

        if (haystack.Contains("music.youtube") || haystack.Contains("yt music"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0xFF, 0x2E, 0x4C),
                Color.FromRgb(0xDF, 0x11, 0x34),
                Color.FromRgb(0xA6, 0x06, 0x22),
                Color.FromRgb(0xFF, 0x3D, 0x5E),
                YouTubeMusicGeo,
                "YM");
        }

        if (haystack.Contains("youtube.com") || haystack.Contains("youtu.be") || haystack.Contains("youtube"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0xFF, 0x20, 0x20),
                Color.FromRgb(0xDA, 0x08, 0x08),
                Color.FromRgb(0x9E, 0x00, 0x00),
                Color.FromRgb(0xFF, 0x38, 0x38),
                YouTubePlayGeo,
                "YT");
        }

        if (haystack.Contains("spotify"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x26, 0xEB, 0x6E),
                Color.FromRgb(0x18, 0xB8, 0x52),
                Color.FromRgb(0x0D, 0x7E, 0x36),
                Color.FromRgb(0x2B, 0xF5, 0x76),
                SpotifyWavesGeo,
                "S");
        }

        if (haystack.Contains("discord"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x73, 0x80, 0xFF),
                Color.FromRgb(0x58, 0x65, 0xF2),
                Color.FromRgb(0x39, 0x43, 0xB8),
                Color.FromRgb(0x7F, 0x8C, 0xFF),
                null,
                "D");
        }

        if (haystack.Contains("twitch"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0xAA, 0x68, 0xFF),
                Color.FromRgb(0x88, 0x3C, 0xEE),
                Color.FromRgb(0x5E, 0x1D, 0xBE),
                Color.FromRgb(0xB4, 0x78, 0xFF),
                null,
                "T");
        }

        if (haystack.Contains("chatgpt") || haystack.Contains("openai"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x22, 0xCF, 0xA2),
                Color.FromRgb(0x10, 0x9E, 0x7A),
                Color.FromRgb(0x09, 0x6E, 0x54),
                Color.FromRgb(0x2D, 0xE0, 0xB2),
                null,
                "AI");
        }

        if (haystack.Contains("github"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x58, 0x68, 0x9B),
                Color.FromRgb(0x3D, 0x48, 0x72),
                Color.FromRgb(0x27, 0x2F, 0x4E),
                Color.FromRgb(0x72, 0x84, 0xC4),
                null,
                "GH");
        }

        if (haystack.Contains("netflix"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0xF6, 0x26, 0x32),
                Color.FromRgb(0xC9, 0x0A, 0x15),
                Color.FromRgb(0x8E, 0x04, 0x0C),
                Color.FromRgb(0xFF, 0x3B, 0x46),
                null,
                "N");
        }

        Color seed = TryParseBrightSeed(hintHex, out var parsed)
            ? parsed
            : FromHue((Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(haystack)) % 360), 0.78, 0.90);

        return PaletteFromBrightColor(seed, mono);
    }

    public static ShortcutBrandPalette PaletteFromBrightColor(Color seed, string monogram)
    {
        RgbToHsv(seed, out double h, out double s, out double v);
        double sat = Math.Max(s, 0.70);
        Color start = FromHue(h, Math.Clamp(sat * 0.92, 0.55, 0.95), Math.Clamp(Math.Max(v, 0.90), 0.86, 0.98));
        Color mid = FromHue((h + 6) % 360, Math.Clamp(sat, 0.65, 1.0), Math.Clamp(Math.Max(v * 0.80, 0.72), 0.66, 0.86));
        Color end = FromHue((h + 14) % 360, Math.Clamp(sat, 0.70, 1.0), Math.Clamp(Math.Max(v * 0.58, 0.50), 0.44, 0.68));
        Color glow = FromHue(h, Math.Clamp(sat, 0.75, 1.0), 0.98);
        return new ShortcutBrandPalette(start, mid, end, glow, null, monogram);
    }

    public static LinearGradientBrush CreateOpaqueGradient(Color start, Color mid, Color end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, start.R, start.G, start.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, mid.R, mid.G, mid.B), 0.52));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, end.R, end.G, end.B), 1.0));
        brush.Freeze();
        return brush;
    }

    public static RadialGradientBrush CreateHoverGlowBrush(Color glowColor)
    {
        var brush = new RadialGradientBrush
        {
            Center = new System.Windows.Point(0.5, 0.5),
            GradientOrigin = new System.Windows.Point(0.5, 0.5),
            RadiusX = 0.52,
            RadiusY = 0.52
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xE0, glowColor.R, glowColor.G, glowColor.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x88, glowColor.R, glowColor.G, glowColor.B), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, glowColor.R, glowColor.G, glowColor.B), 1.0));
        brush.Freeze();
        return brush;
    }

    public static void AttachHoverGlow(
        FrameworkElement interactionTarget,
        Border glowHalo,
        Border innerSheen,
        ScaleTransform cardScale,
        Border? borderHost = null)
    {
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        easeOut.Freeze();

        interactionTarget.MouseEnter += (_, _) =>
        {
            if (SmoothReveal.ReduceMotion)
            {
                glowHalo.Opacity = 0.95;
                innerSheen.Opacity = 0.22;
                cardScale.ScaleX = 1.02;
                cardScale.ScaleY = 1.02;
            }
            else
            {
                glowHalo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.95, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
                innerSheen.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.24, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
                cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.03, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
                cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.03, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
            }

            if (borderHost is not null)
            {
                borderHost.BorderBrush = new SolidColorBrush(Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF));
            }
        };

        interactionTarget.MouseLeave += (_, _) =>
        {
            if (SmoothReveal.ReduceMotion)
            {
                glowHalo.Opacity = 0.0;
                innerSheen.Opacity = 0.0;
                cardScale.ScaleX = 1.0;
                cardScale.ScaleY = 1.0;
            }
            else
            {
                glowHalo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = easeOut });
                innerSheen.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = easeOut });
                cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = easeOut });
                cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = easeOut });
            }

            if (borderHost is not null)
            {
                borderHost.BorderBrush = new SolidColorBrush(Color.FromArgb(0x46, 0xFF, 0xFF, 0xFF));
            }
        };
    }

    public static async void LoadWebFaviconAsync(
        string url,
        System.Windows.Controls.Image targetImg,
        UIElement fallbackVisual,
        Action<Color>? onColorSampled = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return;
        }

        string host = uri.Host.ToLowerInvariant();
        string safeHost = string.Concat(host.Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' ? c : '_'));
        string cacheFile = Path.Combine(FaviconCacheDir, $"{safeHost}.png");

        try
        {
            byte[]? bytes = await Task.Run(async () =>
            {
                if (File.Exists(cacheFile))
                {
                    var cached = await File.ReadAllBytesAsync(cacheFile).ConfigureAwait(false);
                    if (cached.Length > 100) return cached;
                }

                string endpoint = $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz=64";
                using var resp = await FaviconHttp.GetAsync(endpoint).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;

                var downloaded = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (downloaded.Length <= 100) return null;

                Directory.CreateDirectory(FaviconCacheDir);
                await File.WriteAllBytesAsync(cacheFile, downloaded).ConfigureAwait(false);
                return downloaded;
            }).ConfigureAwait(false);

            if (bytes is null || bytes.Length == 0) return;

            var bmp = DecodePngBitmap(bytes);
            if (bmp is null || bmp.PixelWidth < 20) return;

            Color? vibrant = onColorSampled is not null ? TrySampleVibrantColor(bytes) : null;

            await targetImg.Dispatcher.InvokeAsync(() =>
            {
                targetImg.Source = bmp;
                targetImg.Visibility = Visibility.Visible;
                fallbackVisual.Visibility = Visibility.Collapsed;
                if (vibrant.HasValue)
                {
                    onColorSampled?.Invoke(vibrant.Value);
                }
            });
        }
        catch
        {
            // Keep vector/monogram icon cleanly if offline or timed out.
        }
    }

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    public static (BitmapSource? IconImage, Color? DominantColor) ExtractExecutableVisual(string path)
    {
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon is null) return (null, null);
            using var bmp = icon.ToBitmap();
            IntPtr hBitmap = bmp.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                Color? dom = SampleDrawingBitmapColor(bmp);
                return (src, dom);
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }
        catch
        {
            return (null, null);
        }
    }

    private static BitmapImage? DecodePngBitmap(byte[] bytes)
    {
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static Color? TrySampleVibrantColor(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var bmp = new Bitmap(ms);
            return SampleDrawingBitmapColor(bmp);
        }
        catch
        {
            return null;
        }
    }

    private static Color? SampleDrawingBitmapColor(Bitmap bmp)
    {
        long rSum = 0, gSum = 0, bSum = 0, weightSum = 0;
        int stepX = Math.Max(1, bmp.Width / 12);
        int stepY = Math.Max(1, bmp.Height / 12);

        for (int y = 0; y < bmp.Height; y += stepY)
        {
            for (int x = 0; x < bmp.Width; x += stepX)
            {
                var px = bmp.GetPixel(x, y);
                if (px.A < 120) continue;
                int maxC = Math.Max(px.R, Math.Max(px.G, px.B));
                int minC = Math.Min(px.R, Math.Min(px.G, px.B));
                int sat = maxC - minC;
                if (maxC < 30 || (maxC > 245 && minC > 235)) continue;

                int w = 1 + (sat * 3) / 64;
                rSum += px.R * w;
                gSum += px.G * w;
                bSum += px.B * w;
                weightSum += w;
            }
        }

        if (weightSum <= 0) return null;
        return Color.FromRgb(
            (byte)Math.Clamp(rSum / weightSum, 0, 255),
            (byte)Math.Clamp(gSum / weightSum, 0, 255),
            (byte)Math.Clamp(bSum / weightSum, 0, 255));
    }

    private static bool TryParseBrightSeed(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try
        {
            var parsed = (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            RgbToHsv(parsed, out _, out double s, out _);
            if (s < 0.25) return false; // Ignore near-grey defaults like #1E1E26
            color = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double d = max - min;

        h = 0;
        if (d > 1e-5)
        {
            if (Math.Abs(max - r) < 1e-5) h = 60.0 * (((g - b) / d) % 6.0);
            else if (Math.Abs(max - g) < 1e-5) h = 60.0 * (((b - r) / d) + 2.0);
            else h = 60.0 * (((r - g) / d) + 4.0);
            if (h < 0) h += 360.0;
        }

        s = max <= 1e-5 ? 0 : d / max;
        v = max;
    }

    private static Color FromHue(double h, double s, double v)
    {
        double c = v * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = v - c;
        double r = 0, g = 0, b = 0;

        if (h < 60) { r = c; g = x; }
        else if (h < 120) { r = x; g = c; }
        else if (h < 180) { g = c; b = x; }
        else if (h < 240) { g = x; b = c; }
        else if (h < 300) { r = x; b = c; }
        else { r = c; b = x; }

        return Color.FromRgb(
            (byte)Math.Clamp((r + m) * 255.0, 0, 255),
            (byte)Math.Clamp((g + m) * 255.0, 0, 255),
            (byte)Math.Clamp((b + m) * 255.0, 0, 255));
    }
}
