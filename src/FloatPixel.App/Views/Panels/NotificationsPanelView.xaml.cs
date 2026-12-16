using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class NotificationsPanelView : UserControl
{
    private static readonly (Color Bg, Color Fg)[] AvatarPalette =
    [
        (Color.FromRgb(20, 44, 30), Color.FromRgb(134, 239, 172)),
        (Color.FromRgb(22, 39, 58), Color.FromRgb(125, 211, 252)),
        (Color.FromRgb(42, 27, 58), Color.FromRgb(216, 180, 254)),
        (Color.FromRgb(54, 29, 42), Color.FromRgb(249, 168, 212)),
        (Color.FromRgb(54, 35, 22), Color.FromRgb(253, 186, 116)),
        (Color.FromRgb(20, 46, 46), Color.FromRgb(94, 234, 212))
    ];

    private string _lastRenderSignature = string.Empty;
    private HashSet<string> _previousIds = new(StringComparer.Ordinal);
    private bool _wasEmpty = true;

    public event EventHandler? ClearClicked;
    public event EventHandler<string>? RemoveRequested;
    public event EventHandler<AppNotificationItem>? OpenNotificationRequested;

    public NotificationsPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            if (EmptyState.Visibility == Visibility.Visible)
            {
                SmoothReveal.Reveal(EmptyState, 0, 210, offsetY: 8.0, startScale: 0.96);
            }
            else if (NotificationsListPanel.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(
                    NotificationsListPanel,
                    stepMs: 18,
                    maxTotalStaggerMs: 145,
                    durationMs: 215,
                    offsetY: 10.0,
                    startScale: 0.96);
            }
        }
        else
        {
            SmoothReveal.SnapVisible(EmptyState);
            SmoothReveal.SnapChildren(NotificationsListPanel);
        }
    }

    public void Refresh(IReadOnlyList<AppNotificationItem> items, LocalizationService loc, bool showPreview = true)
    {
        HeaderTitle.Text = loc.T("Notifications");
        ClearAllBtn.Content = loc.T("Clear all");
        EmptyTitleText.Text = loc.T("Nothing yet");
        EmptySubText.Text = loc.T("What the island says lands here. Click one to open it.");

        bool empty = items.Count == 0;
        string sig = $"{showPreview}|{string.Join(",", items.Select(n => $"{n.Id}:{(n.IsRead ? 1 : 0)}"))}";
        bool listChanged = !string.Equals(sig, _lastRenderSignature, StringComparison.Ordinal);
        bool stateChanged = _wasEmpty != empty;

        if (!listChanged && !stateChanged && IsVisible && IsLoaded)
        {
            return;
        }

        _lastRenderSignature = sig;
        _wasEmpty = empty;

        if (IsVisible && IsLoaded && stateChanged)
        {
            if (empty)
            {
                SmoothReveal.HideAnimated(HeaderRow, 140, offsetY: -4.0, endScale: 0.98);
                SmoothReveal.CrossSwap(NotificationsScroll, EmptyState, durationMs: 200, offsetY: 8.0);
            }
            else
            {
                SmoothReveal.ShowAnimated(HeaderRow, 180, offsetY: -4.0, startScale: 0.98);
                SmoothReveal.CrossSwap(EmptyState, NotificationsScroll, durationMs: 200, offsetY: 8.0);
            }
        }
        else
        {
            HeaderRow.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            NotificationsScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!IsVisible || !IsLoaded)
            {
                SmoothReveal.SnapVisible(HeaderRow);
                SmoothReveal.SnapVisible(EmptyState);
                SmoothReveal.SnapVisible(NotificationsScroll);
            }
        }

        NotificationsListPanel.Children.Clear();

        if (empty)
        {
            _previousIds.Clear();
            return;
        }

        int unreadCount = items.Count(static n => !n.IsRead);
        HeaderUnreadDot.Visibility = unreadCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        HeaderCountText.Text = unreadCount > 0
            ? $"{items.Count} · {unreadCount}"
            : items.Count.ToString();

        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var mutedBrush = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var iconBtnStyle = (Style)System.Windows.Application.Current.FindResource("IconTabBtnStyle");
        var closeGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_X");
        string removeTip = loc.T("Remove");
        string maskedText = $"••• {loc.T("Preview hidden")}";

        bool animateAll = IsVisible && IsLoaded && (stateChanged || _previousIds.Count == 0);
        var newlyAdded = new List<UIElement>();
        var nextIds = new HashSet<string>(items.Count, StringComparer.Ordinal);

        foreach (var n in items)
        {
            nextIds.Add(n.Id);
            var card = BuildNotificationCard(
                n,
                showPreview,
                maskedText,
                removeTip,
                primaryBrush,
                secondaryBrush,
                mutedBrush,
                subtleBrush,
                iconBtnStyle,
                closeGeo);
            NotificationsListPanel.Children.Add(card);
            if (!animateAll && IsVisible && IsLoaded && !_previousIds.Contains(n.Id))
            {
                newlyAdded.Add(card);
            }
        }

        _previousIds = nextIds;

        if (animateAll)
        {
            SmoothReveal.StaggerChildren(
                NotificationsListPanel,
                stepMs: 18,
                maxTotalStaggerMs: 145,
                durationMs: 215,
                offsetY: 10.0,
                startScale: 0.96);
        }
        else if (newlyAdded.Count > 0)
        {
            SmoothReveal.StaggerElements(
                newlyAdded,
                stepMs: 20,
                maxTotalStaggerMs: 100,
                durationMs: 215,
                offsetY: -8.0,
                startScale: 0.96);
        }
    }

    private FrameworkElement BuildNotificationCard(
        AppNotificationItem item,
        bool showPreview,
        string maskedText,
        string removeTooltip,
        Brush primaryBrush,
        Brush secondaryBrush,
        Brush mutedBrush,
        Brush subtleBrush,
        Style iconBtnStyle,
        Geometry closeGeo)
    {
        var (iconBmp, palette) = ResolveNotificationVisualStyle(item);

        var cardHost = new Grid
        {
            Margin = new Thickness(0, 0, 0, 10),
            ClipToBounds = false
        };

        var glowHalo = new Border
        {
            Margin = new Thickness(-7),
            CornerRadius = new CornerRadius(19),
            Background = ShortcutVisualHelper.CreateHoverGlowBrush(palette.Glow),
            Opacity = 0.0,
            IsHitTestVisible = false
        };
        cardHost.Children.Add(glowHalo);

        var cardScale = new ScaleTransform(1.0, 1.0);
        var card = new Border
        {
            Background = ShortcutVisualHelper.CreateOpaqueGradient(palette.Start, palette.Mid, palette.End),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Cursor = System.Windows.Input.Cursors.Hand,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = cardScale
        };
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");

        var cardLayer = new Grid();
        var sheen = new Border
        {
            IsHitTestVisible = false,
            Opacity = 0.0,
            Background = new LinearGradientBrush(
                Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF),
                new System.Windows.Point(0, 0),
                new System.Windows.Point(0.9, 0.8))
        };
        cardLayer.Children.Add(sheen);

        // Two-column layout: Big App Icon Left | App Name (top) + Title/Content (bottom)
        var cardRow = new Grid { Margin = new Thickness(12, 10, 10, 10) };
        cardRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var avatar = BuildLargeAppAvatar(item.AppName, iconBmp, palette.IconGeometry, primaryBrush);
        avatar.VerticalAlignment = VerticalAlignment.Center;
        avatar.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(avatar, 0);
        cardRow.Children.Add(avatar);

        var rightCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(rightCol, 1);

        // Top Row inside Right Column: App Name (+ unread indicator) | Time + Remove
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftHeader = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var appLabel = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(item.AppName) ? "Windows" : item.AppName,
            Foreground = new SolidColorBrush(Color.FromArgb(0xDF, 0xFF, 0xFF, 0xFF)),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            MaxWidth = 220,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        appLabel.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
        leftHeader.Children.Add(appLabel);

        if (!item.IsRead)
        {
            var unreadDot = new Border
            {
                Width = 6,
                Height = 6,
                Margin = new Thickness(6, 0, 0, 0),
                Background = primaryBrush,
                CornerRadius = new CornerRadius(999),
                VerticalAlignment = VerticalAlignment.Center
            };
            leftHeader.Children.Add(unreadDot);
        }

        headerGrid.Children.Add(leftHeader);

        var rightHeader = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        Grid.SetColumn(rightHeader, 1);

        var lightSubtleBrush = new SolidColorBrush(Color.FromArgb(0xD4, 0xFF, 0xFF, 0xFF));
        lightSubtleBrush.Freeze();
        var lightBodyBrush = new SolidColorBrush(Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF));
        lightBodyBrush.Freeze();

        var timeTxt = new TextBlock
        {
            Text = item.TimeLabel,
            Foreground = lightSubtleBrush,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        timeTxt.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
        rightHeader.Children.Add(timeTxt);

        var removeBtn = new System.Windows.Controls.Button
        {
            Style = (Style)System.Windows.Application.Current.FindResource("MediaCircleIconBtnStyle"),
            Width = 22,
            Height = 22,
            Opacity = 0.72,
            ToolTip = removeTooltip,
            Tag = item.Id,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new System.Windows.Shapes.Path
            {
                Width = 10,
                Height = 10,
                Stretch = Stretch.Uniform,
                Stroke = primaryBrush,
                StrokeThickness = 1.8,
                Data = closeGeo
            }
        };
        removeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            RemoveRequested?.Invoke(this, item.Id);
        };
        rightHeader.Children.Add(removeBtn);
        headerGrid.Children.Add(rightHeader);
        rightCol.Children.Add(headerGrid);

        // Bottom Area inside Right Column: Title + Content
        bool sameAsApp = string.Equals(item.Title?.Trim(), item.AppName?.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!sameAsApp && !string.IsNullOrWhiteSpace(item.Title))
        {
            var titleTxt = new TextBlock
            {
                Text = item.Title,
                Foreground = primaryBrush,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleTxt.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
            rightCol.Children.Add(titleTxt);
        }

        if (!showPreview || !string.IsNullOrWhiteSpace(item.Body))
        {
            var bodyTxt = new TextBlock
            {
                Text = showPreview ? item.Body : maskedText,
                Foreground = sameAsApp ? primaryBrush : lightBodyBrush,
                FontWeight = sameAsApp ? FontWeights.Medium : FontWeights.Normal,
                FontStyle = showPreview ? FontStyles.Normal : FontStyles.Italic,
                FontSize = sameAsApp ? 12.5 : 11.5,
                Margin = new Thickness(0, sameAsApp ? 4 : 2, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 38,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            bodyTxt.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
            rightCol.Children.Add(bodyTxt);
        }

        cardRow.Children.Add(rightCol);
        cardLayer.Children.Add(cardRow);
        card.Child = cardLayer;
        cardHost.Children.Add(card);

        ShortcutVisualHelper.AttachHoverGlow(card, glowHalo, sheen, cardScale, card);
        card.MouseEnter += (_, _) => removeBtn.Opacity = 1.0;
        card.MouseLeave += (_, _) => removeBtn.Opacity = 0.72;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            OpenNotificationRequested?.Invoke(this, item);
        };

        return cardHost;
    }

    public static (BitmapSource? Icon, ShortcutBrandPalette Palette) ResolveNotificationVisualStyle(AppNotificationItem item)
    {
        var (iconBmp, themeColor) = ResolveAppIconAndTheme(item);
        var seedHex = $"#{themeColor.R:X2}{themeColor.G:X2}{themeColor.B:X2}";
        var palette = ShortcutVisualHelper.ResolveBrandStyle(item.AppName ?? "Windows", item.AppAumid ?? item.AppName ?? "Windows", seedHex);
        return (iconBmp, palette);
    }

    private static (BitmapSource? Icon, Color Theme) ResolveAppIconAndTheme(AppNotificationItem item)
    {
        BitmapSource? bmp = null;
        if (item.AppIconBytes is { Length: > 0 })
        {
            try
            {
                var img = new BitmapImage();
                using var ms = new MemoryStream(item.AppIconBytes);
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                bmp = img;

                Color? sampled = ShortcutVisualHelper.SampleBitmapSourceColor(img) ?? SampleIconThemeColor(item.AppIconBytes);
                if (sampled.HasValue) return (bmp, sampled.Value);
            }
            catch { }
        }

        if (bmp is null)
        {
            var (shellBmp, shellColor) = ShortcutVisualHelper.ResolveAppNotificationVisual(item.AppName, item.AppAumid);
            if (shellBmp is not null)
            {
                bmp = shellBmp;
                if (shellColor.HasValue) return (bmp, shellColor.Value);
            }
        }

        string app = (item.AppName ?? string.Empty).ToLowerInvariant();
        if (app.Contains("instagram")) return (bmp, Color.FromRgb(225, 48, 108));
        if (app.Contains("discord")) return (bmp, Color.FromRgb(88, 101, 242));
        if (app.Contains("spotify")) return (bmp, Color.FromRgb(30, 215, 96));
        if (app.Contains("whatsapp")) return (bmp, Color.FromRgb(37, 211, 102));
        if (app.Contains("youtube")) return (bmp, Color.FromRgb(255, 48, 48));
        if (app.Contains("telegram")) return (bmp, Color.FromRgb(42, 171, 238));
        if (app.Contains("slack")) return (bmp, Color.FromRgb(224, 30, 90));
        if (app.Contains("teams")) return (bmp, Color.FromRgb(98, 100, 167));
        if (app.Contains("chrome")) return (bmp, Color.FromRgb(66, 133, 244));
        if (app.Contains("edge")) return (bmp, Color.FromRgb(0, 120, 215));
        if (app.Contains("code")) return (bmp, Color.FromRgb(0, 122, 204));
        if (app.Contains("obs")) return (bmp, Color.FromRgb(48, 46, 56));
        if (app.Contains("float pixel")) return (bmp, Color.FromRgb(34, 197, 94));

        int paletteIdx = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(item.AppName ?? "W")) % AvatarPalette.Length;
        return (bmp, AvatarPalette[paletteIdx].Fg);
    }

    private static Color? SampleIconThemeColor(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var bmp = new Bitmap(ms);
            long r = 0, g = 0, b = 0, count = 0;
            int sx = Math.Max(1, bmp.Width / 8);
            int sy = Math.Max(1, bmp.Height / 8);
            for (int y = 0; y < bmp.Height; y += sy)
            {
                for (int x = 0; x < bmp.Width; x += sx)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.A < 120) continue;
                    int max = Math.Max(px.R, Math.Max(px.G, px.B));
                    int min = Math.Min(px.R, Math.Min(px.G, px.B));
                    if (max < 40 || (max - min) < 18) continue;
                    r += px.R; g += px.G; b += px.B; count++;
                }
            }
            if (count > 0)
            {
                return Color.FromRgb(
                    (byte)Math.Clamp((int)(r / count), 60, 245),
                    (byte)Math.Clamp((int)(g / count), 60, 245),
                    (byte)Math.Clamp((int)(b / count), 60, 245));
            }
        }
        catch { }
        return null;
    }

    private static Border BuildLargeAppAvatar(string? appName, BitmapSource? iconBmp, Geometry? brandGeo, Brush whiteBrush)
    {
        const double avatarSize = 44.0;
        const double corner = 12.0;

        var softGlass = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        softGlass.Freeze();
        var softBorder = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        softBorder.Freeze();

        if (iconBmp is not null)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, avatarSize, avatarSize), corner, corner);
            clip.Freeze();
            var img = new Image
            {
                Source = iconBmp,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            return new Border
            {
                Width = avatarSize,
                Height = avatarSize,
                CornerRadius = new CornerRadius(corner),
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Clip = clip,
                Child = img
            };
        }

        if (brandGeo is not null)
        {
            bool isSpotify = brandGeo == ShortcutVisualHelper.ResolveBrandStyle("spotify", "spotify.com").IconGeometry;
            var iconPath = new System.Windows.Shapes.Path
            {
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                Fill = isSpotify ? System.Windows.Media.Brushes.Transparent : whiteBrush,
                Stroke = whiteBrush,
                StrokeThickness = 1.7,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = brandGeo,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            return new Border
            {
                Width = avatarSize,
                Height = avatarSize,
                Background = softGlass,
                BorderBrush = softBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(corner),
                Child = iconPath
            };
        }

        string clean = string.IsNullOrWhiteSpace(appName) ? "W" : appName.Trim();
        string monogram = GetMonogram(clean);
        var fg = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        fg.Freeze();

        var badge = new Border
        {
            Width = avatarSize,
            Height = avatarSize,
            Background = softGlass,
            BorderBrush = softBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(corner)
        };

        var text = new TextBlock
        {
            Text = monogram,
            Foreground = fg,
            FontWeight = FontWeights.Bold,
            FontSize = 15.5,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
        badge.Child = text;
        return badge;
    }

    private static string GetMonogram(string appName)
    {
        var parts = appName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        }
        return char.ToUpperInvariant(appName[0]).ToString();
    }

    private void ClearAllBtn_Click(object sender, RoutedEventArgs e) => ClearClicked?.Invoke(this, EventArgs.Empty);
}
