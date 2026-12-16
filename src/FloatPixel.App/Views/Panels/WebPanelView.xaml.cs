using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Settings;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Orientation = System.Windows.Controls.Orientation;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class WebPanelView : UserControl
{
    private NotchSettings? _settings;
    private LocalizationService? _loc;
    private Action? _onSave;
    private string _lastPinsSignature = string.Empty;
    private bool _isAddPinOpen;

    public WebPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            if (WebPinsPanel.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(
                    WebPinsPanel,
                    stepMs: 18,
                    maxTotalStaggerMs: 120,
                    durationMs: 210,
                    offsetY: 9.0,
                    startScale: 0.96);
            }
        }
        else
        {
            SmoothReveal.SnapChildren(WebPinsPanel);
            if (!_isAddPinOpen && AddPinBar.Visibility == Visibility.Visible)
            {
                SmoothReveal.SnapVisible(AddPinBar);
                AddPinBar.Visibility = Visibility.Collapsed;
            }
        }
    }

    public void Bind(NotchSettings settings, LocalizationService loc, Action onSave)
    {
        _settings = settings;
        _loc = loc;
        _onSave = onSave;

        AddPinConfirmBtn.Content = loc.T("Add");
        AddPinCancelBtn.Content = loc.T("Cancel");

        string sig = string.Join("|", settings.WebPins.Select(p => $"{p.Name}:{p.Url}:{p.AccentHex}"));
        bool changed = !string.Equals(sig, _lastPinsSignature, StringComparison.Ordinal);
        if (!changed && WebPinsPanel.Children.Count > 0 && IsVisible && IsLoaded)
        {
            return;
        }
        _lastPinsSignature = sig;

        WebPinsPanel.Children.Clear();

        var mutedBrush = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var whiteBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var plusGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Plus");

        foreach (var pin in settings.WebPins.ToList())
        {
            var palette = ShortcutVisualHelper.ResolveBrandStyle(pin.Name, pin.Url, pin.AccentHex);

            var cardHost = new Grid
            {
                Width = 152,
                Height = 62,
                Margin = new Thickness(0, 0, 10, 10),
                ClipToBounds = false
            };

            var glowHalo = new Border
            {
                Margin = new Thickness(-7),
                CornerRadius = new CornerRadius(17),
                Background = ShortcutVisualHelper.CreateHoverGlowBrush(palette.Glow),
                Opacity = 0.0,
                IsHitTestVisible = false
            };
            cardHost.Children.Add(glowHalo);

            var cardScale = new ScaleTransform(1.0, 1.0);
            var cardBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = ShortcutVisualHelper.CreateOpaqueGradient(palette.Start, palette.Mid, palette.End),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Cursor = System.Windows.Input.Cursors.Hand,
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = cardScale
            };

            var cardInnerGrid = new Grid();
            var sheen = new Border
            {
                IsHitTestVisible = false,
                Opacity = 0.0,
                Background = new LinearGradientBrush(
                    Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF),
                    Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF),
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(0.9, 0.8))
            };
            cardInnerGrid.Children.Add(sheen);

            var contentRow = new Grid { Margin = new Thickness(10, 8, 10, 8), VerticalAlignment = VerticalAlignment.Center };
            contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconTile = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(0x44, 0x00, 0x00, 0x00)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                ClipToBounds = true
            };

            var iconStack = new Grid();
            FrameworkElement fallbackVisual = palette.IconGeometry is not null
                ? new System.Windows.Shapes.Path
                {
                    Width = 17,
                    Height = 17,
                    Stretch = Stretch.Uniform,
                    Fill = palette.IconGeometry == ShortcutVisualHelper.ResolveBrandStyle("spotify", "spotify.com").IconGeometry
                        ? System.Windows.Media.Brushes.Transparent
                        : whiteBrush,
                    Stroke = whiteBrush,
                    StrokeThickness = 1.6,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = palette.IconGeometry,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
                : new TextBlock
                {
                    Text = palette.Monogram,
                    Foreground = whiteBrush,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            iconStack.Children.Add(fallbackVisual);

            var faviconImg = new System.Windows.Controls.Image
            {
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(faviconImg, BitmapScalingMode.HighQuality);
            iconStack.Children.Add(faviconImg);
            iconTile.Child = iconStack;
            Grid.SetColumn(iconTile, 0);
            contentRow.Children.Add(iconTile);

            bool hasCustomAccent = !string.Equals(pin.AccentHex, "#1E1E26", StringComparison.OrdinalIgnoreCase) &&
                                   !string.IsNullOrWhiteSpace(pin.AccentHex);
            ShortcutVisualHelper.LoadWebFaviconAsync(
                pin.Url,
                faviconImg,
                fallbackVisual,
                hasCustomAccent ? null : sampled =>
                {
                    var boosted = ShortcutVisualHelper.PaletteFromBrightColor(sampled, palette.Monogram);
                    cardBorder.Background = ShortcutVisualHelper.CreateOpaqueGradient(boosted.Start, boosted.Mid, boosted.End);
                    glowHalo.Background = ShortcutVisualHelper.CreateHoverGlowBrush(boosted.Glow);
                });

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textCol.Children.Add(new TextBlock
            {
                Text = pin.Name,
                Foreground = whiteBrush,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textCol.Children.Add(new TextBlock
            {
                Text = pin.Url.Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase).TrimEnd('/'),
                Foreground = new SolidColorBrush(Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(textCol, 1);
            contentRow.Children.Add(textCol);

            cardInnerGrid.Children.Add(contentRow);

            var btn = new System.Windows.Controls.Button
            {
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                FocusVisualStyle = null,
                ToolTip = $"{pin.Url} ({loc.T("Right-click to remove")})",
                Content = cardInnerGrid
            };
            btn.Template = CreateTransparentButtonTemplate();
            btn.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(pin.Url) { UseShellExecute = true }); } catch { }
            };

            var menu = new System.Windows.Controls.ContextMenu();
            var removeItem = new System.Windows.Controls.MenuItem { Header = loc.T("Remove") };
            removeItem.Click += (_, _) =>
            {
                settings.WebPins.Remove(pin);
                onSave();
                Bind(settings, loc, onSave);
            };
            menu.Items.Add(removeItem);
            btn.ContextMenu = menu;

            cardBorder.Child = btn;
            cardHost.Children.Add(cardBorder);
            ShortcutVisualHelper.AttachHoverGlow(btn, glowHalo, sheen, cardScale, cardBorder);
            System.Windows.Automation.AutomationProperties.SetName(btn, pin.Name);

            WebPinsPanel.Children.Add(cardHost);
        }

        var addBtn = new System.Windows.Controls.Button
        {
            Width = 152,
            Height = 62,
            Margin = new Thickness(0, 0, 10, 10),
            Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
            Background = (Brush)System.Windows.Application.Current.FindResource("DropzoneBgBrush"),
            BorderBrush = (Brush)System.Windows.Application.Current.FindResource("DividerBrush"),
            BorderThickness = new Thickness(1),
            Foreground = mutedBrush
        };

        var addRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        addRow.Children.Add(new System.Windows.Shapes.Path
        {
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            Stroke = mutedBrush,
            StrokeThickness = 1.8,
            Data = plusGeo,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        addRow.Children.Add(new TextBlock { Text = loc.T("Add a site"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        addBtn.Content = addRow;

        addBtn.Click += (_, _) =>
        {
            PinNameBox.Text = string.Empty;
            PinUrlBox.Text = "https://";
            _isAddPinOpen = true;
            SmoothReveal.ShowAnimated(AddPinBar, durationMs: 200, offsetY: 8.0, startScale: 0.97);
            Dispatcher.InvokeAsync(() =>
            {
                PinUrlBox.Focus();
                PinUrlBox.CaretIndex = PinUrlBox.Text.Length;
            }, System.Windows.Threading.DispatcherPriority.Input);
        };
        WebPinsPanel.Children.Add(addBtn);

        if (IsVisible && IsLoaded && changed)
        {
            SmoothReveal.StaggerChildren(
                WebPinsPanel,
                stepMs: 18,
                maxTotalStaggerMs: 120,
                durationMs: 210,
                offsetY: 9.0,
                startScale: 0.96);
        }
    }

    private void CloseAddPinBar()
    {
        _isAddPinOpen = false;
        SmoothReveal.HideAnimated(AddPinBar, durationMs: 160, offsetY: 6.0, endScale: 0.97);
    }

    private void CommitInlinePin()
    {
        if (_settings is null || _loc is null || _onSave is null) return;

        string raw = PinUrlBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw == "https://")
        {
            CloseAddPinBar();
            return;
        }

        if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            raw = "https://" + raw;
        }

        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            string label = string.IsNullOrWhiteSpace(PinNameBox.Text)
                ? uri.Host.Replace("www.", string.Empty)
                : PinNameBox.Text.Trim();
            _settings.WebPins.Add(new WebPinItem { Name = label, Url = uri.ToString(), AccentHex = "#1E1E26" });
            _onSave();
            CloseAddPinBar();
            Bind(_settings, _loc, _onSave);
        }
    }

    private void AddPinConfirmBtn_Click(object sender, RoutedEventArgs e) => CommitInlinePin();

    private void AddPinCancelBtn_Click(object sender, RoutedEventArgs e) => CloseAddPinBar();

    private void PinUrlBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitInlinePin();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseAddPinBar();
            e.Handled = true;
        }
    }

    private static ControlTemplate CreateTransparentButtonTemplate()
    {
        var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
        template.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        return template;
    }
}
