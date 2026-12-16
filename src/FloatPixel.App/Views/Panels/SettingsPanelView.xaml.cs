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
        FullSettingsBtn.Content = _loc.T("Settings…");
        ShapeLabel.Text = _loc.T("Shape");
        SurfaceLabel.Text = _loc.T("Surface");
        AccentLabel.Text = _loc.T("Accent");
        ReduceMotionLabel.Text = _loc.T("Reduce motion");
        TimeFormatLabel.Text = _loc.T("Time format");
        SlimLabel.Text = _loc.T("Slim strip under maximized windows").Split('.')[0];

        BuildSegPills(ShapePills, ["Island", "Notch"], _settings.Shape, v => { _settings.Shape = v; Notify(); });
        BuildSegPills(SurfacePills, ["black", "glass", "graphite"], _settings.Surface, v => { _settings.Surface = v; Notify(); });
        BuildSegPills(TimeFormatPills, ["system", "12h", "24h"], _settings.TimeFormat, v => { _settings.TimeFormat = v; Notify(); });

        AccentDots.Children.Clear();
        var whiteBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        foreach (var (name, brushKey) in Accents)
        {
            bool selected = string.Equals(_settings.Accent, name, StringComparison.OrdinalIgnoreCase);
            var dotBtn = new System.Windows.Controls.Button
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(0),
                Background = (Brush)System.Windows.Application.Current.FindResource(brushKey),
                BorderBrush = selected ? whiteBrush : Brushes.Transparent,
                BorderThickness = new Thickness(selected ? 2 : 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = name
            };
            dotBtn.Resources.Add(typeof(Border), new Style(typeof(Border))
            {
                Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(8)) }
            });
            string captured = name;
            dotBtn.Click += (_, _) => { _settings.Accent = captured; Notify(); };
            AccentDots.Children.Add(dotBtn);
        }

        StyleActivePill(AmPmPillBtn, _settings.ShowAmPm);
        StyleActivePill(SecondsPillBtn, _settings.ShowSeconds);
        DateFormatCycleBtn.Content = _settings.DateFormat;
        CompactDateToggle.IsChecked = _settings.CompactShowDate;
        ReduceMotionToggle.IsChecked = _settings.ReduceMotion ?? false;
        SlimToggle.IsChecked = _settings.SlimWhenCovered;
        _suppress = false;
    }

    private void BuildSegPills(StackPanel host, string[] options, string? current, Action<string> onPick)
    {
        host.Children.Clear();
        foreach (var opt in options)
        {
            bool active = string.Equals(opt, current, StringComparison.OrdinalIgnoreCase);
            var b = new System.Windows.Controls.Button
            {
                Content = opt,
                Style = (Style)System.Windows.Application.Current.FindResource("PillBtnStyle"),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(3, 0, 0, 0),
                FontSize = 11
            };
            StyleActivePill(b, active);
            string captured = opt;
            b.Click += (_, _) => onPick(captured);
            host.Children.Add(b);
        }
    }

    private static void StyleActivePill(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = (Brush)System.Windows.Application.Current.FindResource(active ? "WhitePillBgBrush" : "PillBgBrush");
        btn.Foreground = (Brush)System.Windows.Application.Current.FindResource(active ? "TextInverseBrush" : "TextMutedBrush");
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
