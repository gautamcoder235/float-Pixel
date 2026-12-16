using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Settings;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class SettingsPanelView : UserControl
{
    private static readonly (string Name, string BrushKey)[] Accents =
    [
        ("green", "AccentGreenBrush"),
        ("white", "AccentWhiteBrush"),
        ("blue", "AccentBlueBrush"),
        ("purple", "AccentPurpleBrush"),
        ("pink", "AccentPinkBrush"),
        ("orange", "AccentOrangeBrush"),
        ("teal", "AccentTealBrush")
    ];

    private NotchSettings? _settings;
    private LocalizationService? _loc;
    private Action? _onChanged;
    private bool _suppress;

    public event EventHandler? OpenFullSettingsRequested;

    public SettingsPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var cards = CollectSettingCards();
        if (e.NewValue is true)
        {
            SmoothReveal.StaggerElements(
                cards,
                stepMs: 16,
                maxTotalStaggerMs: 115,
                durationMs: 210,
                offsetY: 8.0,
                startScale: 0.97);
        }
        else
        {
            foreach (var card in cards)
            {
                SmoothReveal.SnapVisible(card);
            }
        }
    }

    private List<UIElement> CollectSettingCards()
    {
        var cards = new List<UIElement>(10);
        if (Content is not Grid root) return cards;

        if (root.Children.Count > 0) cards.Add(root.Children[0]); // Header row
        if (root.Children.Count > 1 && root.Children[1] is ScrollViewer sv && sv.Content is Grid colsGrid && colsGrid.Children.Count >= 2)
        {
            var left = colsGrid.Children[0] as StackPanel;
            var right = colsGrid.Children[1] as StackPanel;
            int maxRows = Math.Max(left?.Children.Count ?? 0, right?.Children.Count ?? 0);
            for (int i = 0; i < maxRows; i++)
            {
                if (left is not null && i < left.Children.Count) cards.Add(left.Children[i]);
                if (right is not null && i < right.Children.Count) cards.Add(right.Children[i]);
            }
        }
        return cards;
    }

    public void Bind(NotchSettings settings, LocalizationService loc, Action onChanged)
    {
        _settings = settings;
        _loc = loc;
        _onChanged = onChanged;
        RefreshUi();
    }

    public void RefreshUi()
    {
        if (_settings is null || _loc is null) return;

        _suppress = true;
        QuickSettingsHeader.Text = _loc.T("Settings");
        FullSettingsBtn.Content = _loc.T("All settings");
        ShapeLabel.Text = _loc.T("Shape");
        SurfaceLabel.Text = _loc.T("Surface");
        AccentLabel.Text = _loc.T("Accent");
        ReduceMotionLabel.Text = _loc.T("Reduce motion");
        TimeFormatLabel.Text = _loc.T("Time");
        AmPmLabel.Text = _loc.T("AM / PM · Sec");
        DateLabel.Text = _loc.T("Date");
        SlimLabel.Text = _loc.T("Slim strip");
        SlimCardRow.ToolTip = _loc.T("Slim strip under maximized windows");

        BuildSegPills(
            ShapePills,
            [("Island", _loc.T("Island")), ("Notch", _loc.T("Notch"))],
            _settings.Shape,
            v => { _settings.Shape = v; Notify(); });
        BuildSegPills(
            SurfacePills,
            [("black", _loc.T("Black")), ("glass", _loc.T("Glass")), ("graphite", _loc.T("Graphite"))],
            _settings.Surface,
            v => { _settings.Surface = v; Notify(); });
        BuildSegPills(
            TimeFormatPills,
            [("system", _loc.T("System")), ("12h", "12h"), ("24h", "24h")],
            _settings.TimeFormat,
            v => { _settings.TimeFormat = v; Notify(); });

        AccentDots.Children.Clear();
        var whiteBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        foreach (var (name, brushKey) in Accents)
        {
            bool selected = string.Equals(_settings.Accent, name, StringComparison.OrdinalIgnoreCase);
            var dotBtn = new System.Windows.Controls.Button
            {
                Width = 17,
                Height = 17,
                Margin = new Thickness(Accents[0].Name == name ? 0 : 4, 0, 0, 0),
                Padding = new Thickness(0),
                Background = (Brush)System.Windows.Application.Current.FindResource(brushKey),
                BorderBrush = selected ? whiteBrush : Brushes.Transparent,
                BorderThickness = new Thickness(selected ? 2 : 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = char.ToUpperInvariant(name[0]) + name[1..]
            };
            dotBtn.Resources.Add(typeof(Border), new Style(typeof(Border))
            {
                Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(8.5)) }
            });
            string captured = name;
            dotBtn.Click += (_, _) => { _settings.Accent = captured; Notify(); };
            AccentDots.Children.Add(dotBtn);
        }

        StyleActivePill(AmPmPillBtn, _settings.ShowAmPm);
        StyleActivePill(SecondsPillBtn, _settings.ShowSeconds);
        DateFormatCycleBtn.Content = _settings.DateFormat;
        DateFormatCycleBtn.Tag = "Active";
        CompactDateToggle.IsChecked = _settings.CompactShowDate;
        ReduceMotionToggle.IsChecked = _settings.ReduceMotion ?? false;
        SlimToggle.IsChecked = _settings.SlimWhenCovered;
        _suppress = false;
    }

    private void BuildSegPills(StackPanel host, (string Value, string Label)[] options, string? current, Action<string> onPick)
    {
        host.Children.Clear();
        var pillStyle = (Style)FindResource("SettingsSegPillStyle");
        for (int i = 0; i < options.Length; i++)
        {
            var (val, label) = options[i];
            bool active = string.Equals(val, current, StringComparison.OrdinalIgnoreCase);
            var b = new System.Windows.Controls.Button
            {
                Content = label,
                Style = pillStyle,
                Tag = active ? "Active" : null,
                Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0)
            };
            string captured = val;
            b.Click += (_, _) => onPick(captured);
            host.Children.Add(b);
        }
    }

    private static void StyleActivePill(System.Windows.Controls.Button btn, bool active)
    {
        btn.Tag = active ? "Active" : null;
    }

    private void Notify()
    {
        _onChanged?.Invoke();
        RefreshUi();
    }

    private void AmPmPillBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null) return;
        _settings.ShowAmPm = !_settings.ShowAmPm;
        Notify();
    }

    private void SecondsPillBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null) return;
        _settings.ShowSeconds = !_settings.ShowSeconds;
        Notify();
    }

    private void DateFormatCycleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_settings is null) return;
        int idx = Array.IndexOf(ClockFormatter.DateFormatOptions, _settings.DateFormat);
        int next = (idx + 1) % ClockFormatter.DateFormatOptions.Length;
        _settings.DateFormat = ClockFormatter.DateFormatOptions[next];
        Notify();
    }

    private void CompactDateToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppress || _settings is null) return;
        _settings.CompactShowDate = CompactDateToggle.IsChecked == true;
        Notify();
    }

    private void ReduceMotionToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppress || _settings is null) return;
        _settings.ReduceMotion = ReduceMotionToggle.IsChecked == true;
        Notify();
    }

    private void SlimToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppress || _settings is null) return;
        _settings.SlimWhenCovered = SlimToggle.IsChecked == true;
        Notify();
    }

    private void FullSettingsBtn_Click(object sender, RoutedEventArgs e) => OpenFullSettingsRequested?.Invoke(this, EventArgs.Empty);
}
