using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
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
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 7)
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SurfaceSubtleBorderBrush");
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var avatar = BuildAvatarBadge(item.AppName);
        avatar.VerticalAlignment = VerticalAlignment.Top;
        avatar.Margin = new Thickness(0, 1, 10, 0);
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
            card.SetResourceReference(Border.BackgroundProperty, "TileHoverBrush");
            removeBtn.Opacity = 1.0;
        };
        card.MouseLeave += (_, _) =>
        {
            card.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
            removeBtn.Opacity = 0.45;
        };

        root.Children.Add(contentCol);
        card.Child = root;
        return card;
    }

    private static Border BuildAvatarBadge(string? appName)
    {
        string clean = string.IsNullOrWhiteSpace(appName) ? "W" : appName.Trim();
        string monogram = GetMonogram(clean);
        int paletteIdx = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(clean)) % AvatarPalette.Length;
        var (bgColor, fgColor) = AvatarPalette[paletteIdx];

        var bg = new SolidColorBrush(bgColor);
        bg.Freeze();
        var fg = new SolidColorBrush(fgColor);
        fg.Freeze();

        var badge = new Border
        {
            Width = 30,
            Height = 30,
            Background = bg,
            BorderThickness = new Thickness(1)
        };
        badge.SetResourceReference(Border.CornerRadiusProperty, "RadiusTile");
        badge.SetResourceReference(Border.BorderBrushProperty, "SurfaceSubtleBorderBrush");

        var text = new TextBlock
        {
            Text = monogram,
            Foreground = fg,
            FontWeight = FontWeights.Bold,
            FontSize = 11.5,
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
