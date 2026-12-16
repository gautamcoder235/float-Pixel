using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Settings;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Orientation = System.Windows.Controls.Orientation;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class WebPanelView : UserControl
{
    public WebPanelView()
    {
        InitializeComponent();
    }

    public void Bind(NotchSettings settings, LocalizationService loc, Action onSave)
    {
        WebHintText.Text = loc.T("Add a site: any page, signed in, one click away.");
        WebPinsPanel.Children.Clear();

        var mutedBrush = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var whiteBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var plusGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Plus");

        foreach (var pin in settings.WebPins)
        {
            var card = new System.Windows.Controls.Button
            {
                Width = 158,
                Height = 62,
                Margin = new Thickness(0, 0, 10, 10),
                Style = (Style)System.Windows.Application.Current.FindResource("TileBtnStyle"),
                Background = TryBrush(pin.AccentHex, (Brush)System.Windows.Application.Current.FindResource("ClipboardHeaderTextBrush")),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left
            };

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = pin.Name, Foreground = whiteBrush, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            sp.Children.Add(new TextBlock { Text = pin.Url.Replace("https://", string.Empty), Foreground = mutedBrush, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
            card.Content = sp;
            card.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(pin.Url) { UseShellExecute = true }); } catch { }
            };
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
            var url = Microsoft.VisualBasic.Interaction.InputBox(loc.T("Add a site"), loc.T("Web"), "https://");
            if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                settings.WebPins.Add(new WebPinItem { Name = uri.Host.Replace("www.", string.Empty), Url = uri.ToString(), AccentHex = "#1E1E26" });
                onSave();
                Bind(settings, loc, onSave);
            }
        };
        WebPinsPanel.Children.Add(addBtn);
    }

    private static Brush TryBrush(string hex, Brush fallback)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return fallback; }
    }
}
