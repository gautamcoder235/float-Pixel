using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Scene;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Orientation = System.Windows.Controls.Orientation;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class ClipboardPanelView : UserControl
{
    private static readonly Geometry PinGeometry = Geometry.Parse("M12,17 V22 M9,3 H15 L14,10 L17,13 V15 H7 V13 L10,10 Z");
    private static readonly Geometry LinkGeometry = Geometry.Parse("M10,13 A5,5 0 0,0 17.54,13.54 L20.54,10.54 A5,5 0 0,0 13.46,3.46 L11.75,5.18 M14,11 A5,5 0 0,0 6.46,10.46 L3.46,13.46 A5,5 0 0,0 10.54,20.54 L12.25,18.82");
    private static readonly Geometry FileGeometry = Geometry.Parse("M14,2 H6 A2,2 0 0,0 4,4 V20 A2,2 0 0,0 6,22 H18 A2,2 0 0,0 20,20 V8 Z M14,2 V8 H20");
    private static readonly Geometry ListGeometry = Geometry.Parse("M8,6 H21 M8,12 H21 M8,18 H21 M3,6 H3.01 M3,12 H3.01 M3,18 H3.01");

    private bool _isListLayout;
    private ClipboardHistoryService? _lastClipboard;
    private string _lastFilter = "All";
    private LocalizationService? _lastLoc;
    private string _lastRenderSignature = string.Empty;

    public event EventHandler<string>? FilterChanged;
    public event EventHandler? ClearClicked;
    public event EventHandler<ClipboardItem>? CopyItemRequested;
    public event EventHandler<ClipboardItem>? PinToggled;
    public event EventHandler<ClipboardItem>? RemoveRequested;
    public event EventHandler<ClipboardItem>? OcrRequested;
    public event EventHandler<bool>? LayoutToggled;

    public ClipboardPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            if (ClipboardCardsPanel.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(
                    ClipboardCardsPanel,
                    stepMs: 14,
                    maxTotalStaggerMs: 155,
                    durationMs: 210,
                    offsetY: 10.0,
                    startScale: 0.96);
            }
        }
        else
        {
            SmoothReveal.SnapChildren(ClipboardCardsPanel);
        }
    }

    public void Refresh(ClipboardHistoryService clipboard, ClipFilter filter, LocalizationService loc, bool clipboardList = false)
        => Refresh(clipboard, filter.ToString(), loc, clipboardList);

    public void Refresh(ClipboardHistoryService clipboard, string filter, LocalizationService loc)
        => Refresh(clipboard, filter, loc, _isListLayout);

    public void Refresh(ClipboardHistoryService clipboard, string filter, LocalizationService loc, bool clipboardList)
    {
        _lastClipboard = clipboard;
        _lastFilter = filter;
        _lastLoc = loc;
        _isListLayout = clipboardList;

        ClipFilterAll.Content = loc.T("All");
        ClipFilterText.Content = loc.T("Text");
        ClipFilterImages.Content = loc.T("Images");
        ClipFilterLinks.Content = loc.T("Links");
        ClipFilterFiles.Content = loc.T("Files");
        ClipFilterPinned.Content = loc.T("Pinned");
        ClipFilterSnippets.Content = loc.T("Snippets");
        ClearBtn.Content = loc.T("Clear");
        LayoutToggleBtn.ToolTip = loc.T(_isListLayout ? "Cards" : "List");
        LayoutToggleIcon.Data = _isListLayout
            ? (Geometry)System.Windows.Application.Current.FindResource("Lucide_LayoutGrid")
            : ListGeometry;

        SetPillStyle(ClipFilterAll, filter == "All");
        SetPillStyle(ClipFilterText, filter == "Text");
        SetPillStyle(ClipFilterImages, filter == "Images");
        SetPillStyle(ClipFilterLinks, filter == "Links");
        SetPillStyle(ClipFilterFiles, filter == "Files");
        SetPillStyle(ClipFilterPinned, filter == "Pinned");
        SetPillStyle(ClipFilterSnippets, filter == "Snippets");

        int takeCount = _isListLayout ? 24 : 24;
        var items = FilterItems(clipboard, filter).Take(takeCount).ToList();
        string renderSig = $"{filter}|{_isListLayout}|{string.Join(",", items.Select(x => $"{x.Id}:{(x.IsPinned ? 1 : 0)}"))}";
        bool listChanged = !string.Equals(renderSig, _lastRenderSignature, StringComparison.Ordinal);
        _lastRenderSignature = renderSig;

        if (!listChanged && ClipboardCardsPanel.Children.Count > 0 && IsVisible && IsLoaded)
        {
            return;
        }

        ClipboardScroll.HorizontalScrollBarVisibility = _isListLayout
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
        ClipboardScroll.VerticalScrollBarVisibility = _isListLayout
            ? ScrollBarVisibility.Auto
            : ScrollBarVisibility.Disabled;
        ClipboardCardsPanel.Orientation = _isListLayout
            ? Orientation.Vertical
            : Orientation.Horizontal;

        ClipboardCardsPanel.Children.Clear();

        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var mutedBrush = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var accentBrush = (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");
        var cardBg = (Brush)System.Windows.Application.Current.FindResource("TileSurfaceBrush");
        var imgHeaderBg = (Brush)System.Windows.Application.Current.FindResource("ClipboardHeaderImageBrush");
        var txtHeaderBg = (Brush)System.Windows.Application.Current.FindResource("ClipboardHeaderTextBrush");
        var imgAccent = (Brush)System.Windows.Application.Current.FindResource("ClipboardImageAccentBrush");
        var imgGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Image");
        var txtGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Type");
        var closeGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_X");
        var iconBtnStyle = (Style)System.Windows.Application.Current.FindResource("IconTabBtnStyle");

        if (items.Count == 0)
        {
            var emptyKey = filter switch
            {
                "Text" => "No text yet",
                "Images" => "No images yet",
                "Links" => "No links yet",
                "Files" => "No files yet",
                "Pinned" => "Nothing pinned",
                "Snippets" => "No snippets yet",
                _ => "Nothing yet"
            };

            var emptyBlock = new TextBlock
            {
                Text = loc.T(emptyKey),
                Foreground = subtleBrush,
                FontSize = (double)System.Windows.Application.Current.FindResource("FontSizeMd"),
                Margin = new Thickness(4, 30, 4, 0)
            };
            ClipboardCardsPanel.Children.Add(emptyBlock);
            if (IsVisible && IsLoaded && listChanged)
            {
                SmoothReveal.Reveal(emptyBlock, 0, 200, offsetY: 8.0, startScale: 0.98);
            }
            return;
        }

        foreach (var item in items)
        {
            bool pinned = IsItemPinned(item);
            bool isLink = !item.IsImage && IsLinkItem(item);
            bool isFile = !item.IsImage && !isLink && IsFileItem(item);
            Geometry kindGeo = item.IsImage ? imgGeo : isLink ? LinkGeometry : isFile ? FileGeometry : txtGeo;
            string kindText = item.IsImage
                ? loc.T("Image")
                : isLink
                    ? loc.T("Link")
                    : isFile
                        ? loc.T("File")
                        : item.Kind == ClipboardItemKind.Snippet
                            ? loc.T("Snippets")
                            : loc.T("Text");

            if (_isListLayout)
            {
                ClipboardCardsPanel.Children.Add(BuildListRow(
                    item, pinned, kindGeo, imgAccent, mutedBrush, secondaryBrush, subtleBrush, accentBrush, cardBg, closeGeo, iconBtnStyle, loc));
            }
            else
            {
                ClipboardCardsPanel.Children.Add(BuildCard(
                    item, pinned, kindGeo, kindText, imgHeaderBg, txtHeaderBg, imgAccent, mutedBrush, secondaryBrush, subtleBrush, accentBrush, cardBg, closeGeo, iconBtnStyle, loc));
            }
        }

        if (IsVisible && IsLoaded && listChanged)
        {
            SmoothReveal.StaggerChildren(
                ClipboardCardsPanel,
                stepMs: 14,
                maxTotalStaggerMs: 155,
                durationMs: 210,
                offsetY: 10.0,
                startScale: 0.96);
        }
    }

    private Border BuildCard(
        ClipboardItem item,
        bool pinned,
        Geometry kindGeo,
        string kindText,
        Brush imgHeaderBg,
        Brush txtHeaderBg,
        Brush imgAccent,
        Brush mutedBrush,
        Brush secondaryBrush,
        Brush subtleBrush,
        Brush accentBrush,
        Brush cardBg,
        Geometry closeGeo,
        Style iconBtnStyle,
        LocalizationService loc)
    {
        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var normalBorder = (Brush)System.Windows.Application.Current.FindResource("SurfaceSubtleBorderBrush");
        var hoverBg = (Brush)System.Windows.Application.Current.FindResource("TileHoverBrush");

        var card = new Border
        {
            Width = 172,
            Height = 152,
            CornerRadius = new CornerRadius(14),
            Background = cardBg,
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 10, 2),
            Cursor = System.Windows.Input.Cursors.Hand,
            ClipToBounds = true
        };
        card.SizeChanged += (s, _) =>
        {
            if (s is Border b && b.ActualWidth > 0 && b.ActualHeight > 0)
            {
                var clipGeo = new RectangleGeometry(new Rect(0, 0, b.ActualWidth, b.ActualHeight), 14, 14);
                clipGeo.Freeze();
                b.Clip = clipGeo;
            }
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Minimal top row: kind icon + time only (no size), pin & remove actions right
        var topGrid = new Grid { Margin = new Thickness(10, 7, 6, 2) };
        var labelRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        labelRow.Children.Add(new System.Windows.Shapes.Path
        {
            Width = 11,
            Height = 11,
            Stretch = Stretch.Uniform,
            Stroke = item.IsImage ? imgAccent : mutedBrush,
            StrokeThickness = 1.75,
            Data = kindGeo,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        labelRow.Children.Add(new TextBlock
        {
            Text = item.AgeLabel,
            Foreground = subtleBrush,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        });

        var actionsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.65
        };
        if (item.IsImage &&
            System.Windows.Application.Current.TryFindResource("Lucide_ScanText") is Geometry scanGeo)
        {
            actionsRow.Children.Add(CreateCardActionButton(
                scanGeo,
                imgAccent,
                iconBtnStyle,
                "OCR",
                () => OcrRequested?.Invoke(this, item)));
        }
        actionsRow.Children.Add(CreateCardActionButton(
            PinGeometry,
            pinned ? accentBrush : subtleBrush,
            iconBtnStyle,
            loc.T("Pinned"),
            () => PinToggled?.Invoke(this, item)));
        actionsRow.Children.Add(CreateCardActionButton(
            closeGeo,
            subtleBrush,
            iconBtnStyle,
            loc.T("Remove"),
            () => RemoveRequested?.Invoke(this, item)));

        topGrid.Children.Add(labelRow);
        topGrid.Children.Add(actionsRow);
        grid.Children.Add(topGrid);

        if (item.IsImage && !string.IsNullOrEmpty(item.ImagePath) && File.Exists(item.ImagePath))
        {
            var img = new System.Windows.Controls.Image
            {
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            LoadBitmapAsync(img, item.ImagePath);
            var imgFrame = new Border
            {
                Margin = new Thickness(7, 2, 7, 7),
                CornerRadius = new CornerRadius(10),
                Background = cardBg,
                ClipToBounds = true,
                Child = img
            };
            imgFrame.SizeChanged += (s, _) =>
            {
                if (s is Border b && b.ActualWidth > 0 && b.ActualHeight > 0)
                {
                    var g = new RectangleGeometry(new Rect(0, 0, b.ActualWidth, b.ActualHeight), 10, 10);
                    g.Freeze();
                    b.Clip = g;
                }
            };
            Grid.SetRow(imgFrame, 1);
            grid.Children.Add(imgFrame);
        }
        else
        {
            var body = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Text) ? item.Preview : item.Text.Trim(),
                Foreground = primaryBrush,
                FontSize = 12,
                LineHeight = 17,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(10, 2, 10, 10),
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetRow(body, 1);
            grid.Children.Add(body);
        }

        card.MouseEnter += (_, _) =>
        {
            card.Background = hoverBg;
            actionsRow.Opacity = 1.0;
        };
        card.MouseLeave += (_, _) =>
        {
            card.Background = cardBg;
            actionsRow.Opacity = 0.65;
        };

        card.Child = grid;
        AttachCopyClick(card, item);
        return card;
    }

    private Border BuildListRow(
        ClipboardItem item,
        bool pinned,
        Geometry kindGeo,
        Brush imgAccent,
        Brush mutedBrush,
        Brush secondaryBrush,
        Brush subtleBrush,
        Brush accentBrush,
        Brush cardBg,
        Geometry closeGeo,
        Style iconBtnStyle,
        LocalizationService loc)
    {
        var row = new Border
        {
            Height = 46,
            CornerRadius = new CornerRadius(12),
            Background = cardBg,
            Margin = new Thickness(0, 0, 4, 6),
            Padding = new Thickness(10, 6, 6, 6),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new System.Windows.Shapes.Path
        {
            Width = 12,
            Height = 12,
            Stretch = Stretch.Uniform,
            Stroke = item.IsImage ? imgAccent : mutedBrush,
            StrokeThickness = 1.8,
            Data = kindGeo,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(icon);

        var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textCol.Children.Add(new TextBlock
        {
            Text = item.IsImage ? loc.T("Image") : item.Preview,
            Foreground = secondaryBrush,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textCol.Children.Add(new TextBlock
        {
            Text = item.AgeLabel,
            Foreground = subtleBrush,
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(textCol, 1);
        grid.Children.Add(textCol);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };
        actions.Children.Add(CreateCardActionButton(
            PinGeometry,
            pinned ? accentBrush : subtleBrush,
            iconBtnStyle,
            loc.T("Pinned"),
            () => PinToggled?.Invoke(this, item)));
        actions.Children.Add(CreateCardActionButton(
            closeGeo,
            subtleBrush,
            iconBtnStyle,
            loc.T("Remove"),
            () => RemoveRequested?.Invoke(this, item)));
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        row.Child = grid;
        AttachCopyClick(row, item);
        return row;
    }

    private static System.Windows.Controls.Button CreateCardActionButton(
        Geometry iconGeo,
        Brush strokeBrush,
        Style iconBtnStyle,
        string tooltip,
        Action onClick)
    {
        var btn = new System.Windows.Controls.Button
        {
            Style = iconBtnStyle,
            Width = 24,
            Height = 24,
            Padding = new Thickness(2),
            ToolTip = tooltip,
            Margin = new Thickness(0)
        };
        btn.Content = new System.Windows.Shapes.Path
        {
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform,
            Stroke = strokeBrush,
            StrokeThickness = 1.8,
            Data = iconGeo
        };
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return btn;
    }

    private void AttachCopyClick(Border container, ClipboardItem item)
    {
        container.MouseLeftButtonUp += (_, e) =>
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            CopyItemRequested?.Invoke(this, item);
        };
    }

    private static bool IsInsideButton(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is System.Windows.Controls.Button) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private static IEnumerable<ClipboardItem> FilterItems(ClipboardHistoryService clipboard, string filter)
        => clipboard.Filter(filter);

    private static bool IsItemPinned(ClipboardItem item) => item.IsPinned;

    private static bool IsLinkItem(ClipboardItem item) => item.IsLink;

    private static bool IsFileItem(ClipboardItem item) => item.IsFile;

    private static void SetPillStyle(System.Windows.Controls.Button btn, bool active)
        => btn.Style = (Style)System.Windows.Application.Current.FindResource(active ? "WhitePillBtnStyle" : "PillBtnStyle");

    private static async void LoadBitmapAsync(System.Windows.Controls.Image target, string path)
    {
        try
        {
            var img = await Task.Run(() =>
            {
                if (!File.Exists(path)) return null;
                return LoadBitmap(File.ReadAllBytes(path));
            }).ConfigureAwait(false);
            if (img is null) return;
            await target.Dispatcher.InvokeAsync(() => target.Source = img);
        }
        catch { }
    }

    private static BitmapImage? LoadBitmap(byte[] bytes)
    {
        try
        {
            var img = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    private void ClipFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string filter)
        {
            FilterChanged?.Invoke(this, filter);
        }
    }

    private void ClearBtn_Click(object sender, RoutedEventArgs e) => ClearClicked?.Invoke(this, EventArgs.Empty);

    private void ClipboardScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_isListLayout) return;
        ClipboardScroll.ScrollToHorizontalOffset(ClipboardScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private void LayoutToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _isListLayout = !_isListLayout;
        LayoutToggled?.Invoke(this, _isListLayout);
        if (_lastClipboard is not null && _lastLoc is not null)
        {
            Refresh(_lastClipboard, _lastFilter, _lastLoc, _isListLayout);
        }
    }
}
