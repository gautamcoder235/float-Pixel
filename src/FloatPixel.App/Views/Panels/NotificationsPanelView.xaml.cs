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

    private Border BuildNotificationCard(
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
        var (iconBmp, themeColor) = ResolveAppIconAndTheme(item);

        // App-themed translucent wash over dark obsidian surface (matching NotchPixel)
        var normalBg = CreateAppThemeCardBrush(themeColor, hover: false);
        var hoverBg = CreateAppThemeCardBrush(themeColor, hover: true);
        var normalBorder = new SolidColorBrush(Color.FromArgb(0x36, themeColor.R, themeColor.G, themeColor.B));
        normalBorder.Freeze();
        var hoverBorder = new SolidColorBrush(Color.FromArgb(0x5E, themeColor.R, themeColor.G, themeColor.B));
        hoverBorder.Freeze();

        var card = new Border
        {
            Background = normalBg,
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 7)
        };
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var avatar = BuildAvatarBadge(item.AppName, iconBmp, themeColor);
        avatar.VerticalAlignment = VerticalAlignment.Center;
        avatar.Margin = new Thickness(0, 0, 11, 0);
        root.Children.Add(avatar);

        var contentCol = new StackPanel();
        Grid.SetColumn(contentCol, 1);

        // Top meta row: app name pill + unread dot | timestamp + remove button
        var metaGrid = new Grid();
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftMeta = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var appPill = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        appPill.SetResourceReference(Border.BackgroundProperty, "PillBgBrush");
        appPill.SetResourceReference(Border.BorderBrushProperty, "SurfaceSubtleBorderBrush");
        appPill.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");

        var appLabel = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(item.AppName) ? "Windows" : item.AppName,
            Foreground = secondaryBrush,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            MaxWidth = 175,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        appLabel.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
        appPill.Child = appLabel;
        leftMeta.Children.Add(appPill);

        if (!item.IsRead)
        {
            var unreadDot = new Border
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            unreadDot.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");
            unreadDot.SetResourceReference(Border.BackgroundProperty, "ActiveAccentBrush");
            leftMeta.Children.Add(unreadDot);
        }

        metaGrid.Children.Add(leftMeta);

        var rightMeta = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        Grid.SetColumn(rightMeta, 1);

        var timeTxt = new TextBlock
        {
            Text = item.TimeLabel,
            Foreground = subtleBrush,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        timeTxt.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveMonoFont");
        rightMeta.Children.Add(timeTxt);

        var removeBtn = new System.Windows.Controls.Button
        {
            Style = iconBtnStyle,
            Width = 22,
            Height = 22,
            Opacity = 0.45,
            ToolTip = removeTooltip,
            Tag = item.Id,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new System.Windows.Shapes.Path
            {
                Width = 10,
                Height = 10,
                Stretch = Stretch.Uniform,
                Stroke = mutedBrush,
                StrokeThickness = 1.8,
                Data = closeGeo
            }
        };
        removeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            RemoveRequested?.Invoke(this, item.Id);
        };
        rightMeta.Children.Add(removeBtn);
        metaGrid.Children.Add(rightMeta);
        contentCol.Children.Add(metaGrid);

        // Title
        var titleTxt = new TextBlock
        {
            Text = item.Title,
            Foreground = primaryBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Margin = new Thickness(0, 5, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleTxt.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
        contentCol.Children.Add(titleTxt);

        // Body (privacy-masked when NotifyShowPreview is false)
        if (!showPreview || !string.IsNullOrWhiteSpace(item.Body))
        {
            var bodyTxt = new TextBlock
            {
                Text = showPreview ? item.Body : maskedText,
                Foreground = showPreview ? mutedBrush : subtleBrush,
                FontStyle = showPreview ? FontStyles.Normal : FontStyles.Italic,
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 34,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            bodyTxt.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
            contentCol.Children.Add(bodyTxt);
        }

        card.MouseEnter += (_, _) =>
        {
            card.Background = hoverBg;
            card.BorderBrush = hoverBorder;
            removeBtn.Opacity = 1.0;
        };
        card.MouseLeave += (_, _) =>
        {
            card.Background = normalBg;
            card.BorderBrush = normalBorder;
            removeBtn.Opacity = 0.45;
        };

        root.Children.Add(contentCol);
        card.Child = root;
        return card;
    }

    private static (BitmapImage? Icon, Color Theme) ResolveAppIconAndTheme(AppNotificationItem item)
    {
        BitmapImage? bmp = null;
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

                Color? sampled = SampleIconThemeColor(item.AppIconBytes);
                if (sampled.HasValue) return (bmp, sampled.Value);
            }
            catch { }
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

    private static Brush CreateAppThemeCardBrush(Color c, bool hover)
    {
        byte leftAlpha = hover ? (byte)0x38 : (byte)0x26;
        byte rightAlpha = hover ? (byte)0x16 : (byte)0x0E;
        var grad = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(leftAlpha, c.R, c.G, c.B), 0.0),
                new GradientStop(Color.FromArgb(rightAlpha, c.R, c.G, c.B), 0.65),
                new GradientStop(hover ? Color.FromArgb(0xE8, 0x1D, 0x1D, 0x24) : Color.FromArgb(0xDC, 0x14, 0x14, 0x19), 1.0)
            ]
        };
        grad.Freeze();
        return grad;
    }

    private static Border BuildAvatarBadge(string? appName, BitmapImage? iconBmp, Color themeColor)
    {
        if (iconBmp is not null)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, 32, 32), 9, 9);
            clip.Freeze();
            var img = new Image
            {
                Source = iconBmp,
                Stretch = Stretch.UniformToFill,
                Clip = clip
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            var border = new SolidColorBrush(Color.FromArgb(0x38, themeColor.R, themeColor.G, themeColor.B));
            border.Freeze();
            return new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(9),
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Child = img
            };
        }

        string clean = string.IsNullOrWhiteSpace(appName) ? "W" : appName.Trim();
        string monogram = GetMonogram(clean);

        var bg = new SolidColorBrush(Color.FromArgb(0x36, themeColor.R, themeColor.G, themeColor.B));
        bg.Freeze();
        var borderFallback = new SolidColorBrush(Color.FromArgb(0x4A, themeColor.R, themeColor.G, themeColor.B));
        borderFallback.Freeze();
        var fg = new SolidColorBrush(Color.FromRgb(
            (byte)Math.Min(255, themeColor.R + 75),
            (byte)Math.Min(255, themeColor.G + 75),
            (byte)Math.Min(255, themeColor.B + 75)));
        fg.Freeze();

        var badge = new Border
        {
            Width = 32,
            Height = 32,
            Background = bg,
            BorderBrush = borderFallback,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9)
        };

        var text = new TextBlock
        {
            Text = monogram,
            Foreground = fg,
            FontWeight = FontWeights.Bold,
            FontSize = 12,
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
