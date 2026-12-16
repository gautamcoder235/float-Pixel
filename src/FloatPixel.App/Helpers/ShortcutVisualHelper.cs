using System.Collections.Concurrent;
using System.Diagnostics;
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
    private static readonly ConcurrentDictionary<string, (BitmapSource? Icon, Color? Color)> AppIconCache = new(StringComparer.OrdinalIgnoreCase);
    private static BitmapImage? _bundledAppLogo;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int cx; public int cy; }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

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
                Color.FromRgb(0x64, 0x2B, 0x37),
                Color.FromRgb(0x4B, 0x21, 0x2B),
                Color.FromRgb(0x36, 0x19, 0x21),
                Color.FromRgb(0xE8, 0x64, 0x7A),
                YouTubeMusicGeo,
                "YM");
        }

        if (haystack.Contains("youtube.com") || haystack.Contains("youtu.be") || haystack.Contains("youtube"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x62, 0x2A, 0x2C),
                Color.FromRgb(0x4A, 0x21, 0x23),
                Color.FromRgb(0x35, 0x18, 0x1A),
                Color.FromRgb(0xE5, 0x5E, 0x5E),
                YouTubePlayGeo,
                "YT");
        }

        if (haystack.Contains("spotify"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x26, 0x5B, 0x40),
                Color.FromRgb(0x1E, 0x47, 0x32),
                Color.FromRgb(0x17, 0x34, 0x25),
                Color.FromRgb(0x58, 0xD6, 0x8D),
                SpotifyWavesGeo,
                "S");
        }

        if (haystack.Contains("discord"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x3B, 0x42, 0x78),
                Color.FromRgb(0x2E, 0x34, 0x5F),
                Color.FromRgb(0x23, 0x28, 0x48),
                Color.FromRgb(0x88, 0x94, 0xEE),
                null,
                "D");
        }

        if (haystack.Contains("twitch"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x4E, 0x34, 0x76),
                Color.FromRgb(0x3C, 0x28, 0x5B),
                Color.FromRgb(0x2C, 0x1E, 0x44),
                Color.FromRgb(0xAA, 0x88, 0xEC),
                null,
                "T");
        }

        if (haystack.Contains("chatgpt") || haystack.Contains("openai"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x23, 0x5A, 0x4E),
                Color.FromRgb(0x1B, 0x46, 0x3C),
                Color.FromRgb(0x15, 0x34, 0x2D),
                Color.FromRgb(0x5A, 0xCE, 0xB2),
                null,
                "AI");
        }

        if (haystack.Contains("github"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x36, 0x3F, 0x5B),
                Color.FromRgb(0x2A, 0x31, 0x48),
                Color.FromRgb(0x20, 0x25, 0x38),
                Color.FromRgb(0x8A, 0x9D, 0xCA),
                null,
                "GH");
        }

        if (haystack.Contains("netflix"))
        {
            return new ShortcutBrandPalette(
                Color.FromRgb(0x61, 0x27, 0x2C),
                Color.FromRgb(0x49, 0x1E, 0x22),
                Color.FromRgb(0x34, 0x16, 0x1A),
                Color.FromRgb(0xDF, 0x5E, 0x68),
                null,
                "N");
        }

        Color seed = TryParseBrightSeed(hintHex, out var parsed)
            ? parsed
            : FromHue((Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(haystack)) % 360), 0.48, 0.38);

        return PaletteFromBrightColor(seed, mono);
    }

    public static ShortcutBrandPalette PaletteFromBrightColor(Color seed, string monogram)
    {
        RgbToHsv(seed, out double h, out double s, out _);
        double mutedSat = Math.Clamp(s > 0.05 ? s * 0.52 : 0.38, 0.28, 0.54);
        Color start = FromHue(h, mutedSat, 0.39);
        Color mid = FromHue((h + 5) % 360, Math.Clamp(mutedSat * 0.90, 0.25, 0.48), 0.30);
        Color end = FromHue((h + 12) % 360, Math.Clamp(mutedSat * 0.84, 0.22, 0.42), 0.22);
        Color glow = FromHue(h, Math.Clamp(Math.Max(s, 0.55) * 0.78, 0.48, 0.78), 0.86);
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
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x76, glowColor.R, glowColor.G, glowColor.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x34, glowColor.R, glowColor.G, glowColor.B), 0.55));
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
                glowHalo.Opacity = 0.85;
                innerSheen.Opacity = 0.11;
                cardScale.ScaleX = 1.015;
                cardScale.ScaleY = 1.015;
            }
            else
            {
                glowHalo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.85, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
                innerSheen.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.11, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
                cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.02, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
                cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.02, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut });
            }

            if (borderHost is not null)
            {
                borderHost.BorderBrush = new SolidColorBrush(Color.FromArgb(0x5C, 0xFF, 0xFF, 0xFF));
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
                borderHost.BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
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

    public static (BitmapSource? IconImage, Color? DominantColor) ResolveAppNotificationVisual(string? appName, string? appAumid)
    {
        string key = $"{appAumid?.Trim()}|{appName?.Trim()}";
        if (string.IsNullOrWhiteSpace(key.Replace("|", string.Empty)))
        {
            return (null, null);
        }

        if (AppIconCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var resolved = ResolveAppNotificationVisualUncached(appName, appAumid);
        if (resolved.IconImage is not null)
        {
            AppIconCache.TryAdd(key, resolved);
        }
        return resolved;
    }

    private static (BitmapSource? IconImage, Color? DominantColor) ResolveAppNotificationVisualUncached(string? appName, string? appAumid)
    {
        string cleanName = (appName ?? string.Empty).Trim();
        if (string.Equals(cleanName, "Float Pixel", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cleanName, "NotchPixel", StringComparison.OrdinalIgnoreCase))
        {
            _bundledAppLogo ??= LoadPackLogo();
            if (_bundledAppLogo is not null)
            {
                return (_bundledAppLogo, Color.FromRgb(0x22, 0xC5, 0x5E));
            }
        }

        if (!string.IsNullOrWhiteSpace(appAumid))
        {
            // 1. Direct .exe AUMID / path
            if (File.Exists(appAumid))
            {
                var exeVis = ExtractExecutableVisual(appAumid);
                if (exeVis.IconImage is not null) return exeVis;
            }

            // 2. Shell AppsFolder lookup handles UWP, MSIX, Chrome/Edge PWAs & registered Win32 AUMIDs
            var appsFolderVis = TryExtractShellItemIcon($"shell:AppsFolder\\{appAumid}", 96);
            if (appsFolderVis.IconImage is not null) return appsFolderVis;
        }

        // 3. Start Menu shortcut (.lnk) match by app display name
        if (!string.IsNullOrWhiteSpace(cleanName))
        {
            string? lnkPath = FindMatchingStartMenuShortcut(cleanName);
            if (!string.IsNullOrWhiteSpace(lnkPath))
            {
                var lnkVis = TryExtractShellItemIcon(lnkPath, 96);
                if (lnkVis.IconImage is not null) return lnkVis;
            }

            // 4. Running process executable match by app name
            string normalizedApp = NormalizeToken(cleanName);
            if (normalizedApp.Length >= 3)
            {
                foreach (var proc in Process.GetProcesses())
                {
                    try
                    {
                        string pNorm = NormalizeToken(proc.ProcessName);
                        if (pNorm.Equals(normalizedApp, StringComparison.OrdinalIgnoreCase) ||
                            pNorm.Contains(normalizedApp, StringComparison.OrdinalIgnoreCase) ||
                            normalizedApp.Contains(pNorm, StringComparison.OrdinalIgnoreCase))
                        {
                            string? exePath = proc.MainModule?.FileName;
                            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                            {
                                var procVis = ExtractExecutableVisual(exePath);
                                if (procVis.IconImage is not null) return procVis;
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
        }

        return (null, null);
    }

    private static BitmapImage? LoadPackLogo()
    {
        try
        {
            var bmp = new BitmapImage(new Uri("pack://application:,,,/Assets/logo-128.png"));
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static string NormalizeToken(string text)
        => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    public static string? FindMatchingStartMenuShortcut(string appName)
    {
        string targetNorm = NormalizeToken(appName);
        if (targetNorm.Length < 2) return null;

        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        ];

        string? partialMatch = null;
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            try
            {
                foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    string stem = Path.GetFileNameWithoutExtension(lnk);
                    string stemNorm = NormalizeToken(stem);
                    if (string.Equals(stemNorm, targetNorm, StringComparison.OrdinalIgnoreCase))
                    {
                        return lnk;
                    }
                    if (partialMatch is null && stemNorm.Length >= 3 &&
                        (stemNorm.Contains(targetNorm, StringComparison.OrdinalIgnoreCase) ||
                         targetNorm.Contains(stemNorm, StringComparison.OrdinalIgnoreCase)))
                    {
                        partialMatch = lnk;
                    }
                }
            }
            catch { }
        }
        return partialMatch;
    }

    private static (BitmapSource? IconImage, Color? DominantColor) TryExtractShellItemIcon(string parsingPath, int size)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(parsingPath, IntPtr.Zero, iid, out factory);
            if (hr != 0 || factory is null) return (null, null);

            const int SIIGBF_BIGGERSIZEOK = 0x01;
            const int SIIGBF_ICONONLY = 0x04;
            var sz = new NativeSize { cx = size, cy = size };
            hr = factory.GetImage(sz, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(sz, SIIGBF_BIGGERSIZEOK, out hBitmap);
            }
            if (hr != 0 || hBitmap == IntPtr.Zero) return (null, null);

            var src = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            var dom = SampleBitmapSourceColor(src);
            return (src, dom);
        }
        catch
        {
            return (null, null);
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (factory is not null && Marshal.IsComObject(factory))
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }

    public static Color? SampleBitmapSourceColor(BitmapSource source)
    {
        try
        {
            var converted = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            int w = converted.PixelWidth;
            int h = converted.PixelHeight;
            if (w <= 0 || h <= 0) return null;

            int stride = w * 4;
            var pixels = new byte[h * stride];
            converted.CopyPixels(pixels, stride, 0);

            long rSum = 0, gSum = 0, bSum = 0, weightSum = 0;
            int stepX = Math.Max(1, w / 12);
            int stepY = Math.Max(1, h / 12);

            for (int y = 0; y < h; y += stepY)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < w; x += stepX)
                {
                    int idx = rowOffset + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];
                    byte a = pixels[idx + 3];
                    if (a < 120) continue;
                    int maxC = Math.Max(r, Math.Max(g, b));
                    int minC = Math.Min(r, Math.Min(g, b));
                    int sat = maxC - minC;
                    if (maxC < 30 || (maxC > 245 && minC > 235)) continue;

                    int weight = 1 + (sat * 3) / 64;
                    rSum += r * weight;
                    gSum += g * weight;
                    bSum += b * weight;
                    weightSum += weight;
                }
            }

            if (weightSum <= 0) return null;
            return Color.FromRgb(
                (byte)Math.Clamp(rSum / weightSum, 0, 255),
                (byte)Math.Clamp(gSum / weightSum, 0, 255),
                (byte)Math.Clamp(bSum / weightSum, 0, 255));
        }
        catch
        {
            return null;
        }
    }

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
