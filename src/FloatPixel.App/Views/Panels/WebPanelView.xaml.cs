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
            SmoothReveal.Reveal(WebHintText, delayMs: 55, durationMs: 200, offsetY: 6.0, startScale: 1.0);
        }
        else
        {
            SmoothReveal.SnapChildren(WebPinsPanel);
            SmoothReveal.SnapVisible(WebHintText);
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

        WebHintText.Text = loc.T("Add a site: any page, signed in, one click away.");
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
            var card = new System.Windows.Controls.Button
            {
                Width = 158,
                Height = 62,
                Margin = new Thickness(0, 0, 10, 10),
                Style = (Style)System.Windows.Application.Current.FindResource("TileBtnStyle"),
                Background = TryBrush(pin.AccentHex, (Brush)System.Windows.Application.Current.FindResource("ClipboardHeaderTextBrush")),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                ToolTip = $"{pin.Url} (Right-click to remove)"
            };

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = pin.Name, Foreground = whiteBrush, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(new TextBlock { Text = pin.Url.Replace("https://", string.Empty), Foreground = mutedBrush, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
            card.Content = sp;
            card.Click += (_, _) =>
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
            card.ContextMenu = menu;

            WebPinsPanel.Children.Add(card);
        }

        var addBtn = new System.Windows.Controls.Button
        {
            Width = 158,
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

    private static Brush TryBrush(string hex, Brush fallback)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return fallback; }
    }
}
