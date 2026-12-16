using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class WidgetsPanelView : UserControl
{
    private string _savedNote = string.Empty;
    private LocalizationService? _lastLoc;

    public event EventHandler? OpenNotificationsRequested;
    public event EventHandler? TimerToggleRequested;
    public event EventHandler? TimerMinusRequested;
    public event EventHandler? TimerPlusRequested;
    public event EventHandler<string>? NoteSaved;

    public WidgetsPanelView()
    {
        InitializeComponent();
    }

    public void BuildCalendar(Brush accentBrush, LocalizationService loc)
    {
        _lastLoc = loc;
        FocusTitleText.Text = loc.T("Focus timer");
        CenterBellBtn.ToolTip = loc.T("Notifications");
        QuickNoteTitleText.Text = loc.T("Note");
        QuickNoteSaveBtn.Content = loc.T("Done");
        NoteToggleBtn.ToolTip = string.IsNullOrWhiteSpace(_savedNote) ? loc.T("Click to write a note") : _savedNote;

        var now = DateTime.Now;
        CalDayNum.Text = now.Day.ToString();
        CalDayName.Text = now.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
        CalMonthName.Text = now.ToString("MMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        int week = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(now, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Sunday);
        CalWeekLabel.Text = loc.T("Week {0}", week);

        CalWeekStrip.Children.Clear();
        var startOfWeek = now.Date.AddDays(-(int)now.DayOfWeek);
        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var secondaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var inverseBrush = (Brush)System.Windows.Application.Current.FindResource("TextInverseBrush");

        for (int i = 0; i < 7; i++)
        {
            var d = startOfWeek.AddDays(i);
            bool today = d.Date == now.Date;
            var box = new Border
            {
                Background = today ? accentBrush : Brushes.Transparent,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(0, 3, 0, 3)
            };
            var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = d.ToString("ddd", CultureInfo.InvariantCulture)[..1],
                FontSize = 10,
                Foreground = today ? inverseBrush : subtleBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = d.Day.ToString(),
                FontSize = 11.5,
                FontWeight = today ? FontWeights.Bold : FontWeights.Normal,
                Foreground = today ? inverseBrush : secondaryBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            box.Child = sp;
            CalWeekStrip.Children.Add(box);
        }
    }

    public void SetNoteText(string? noteText)
    {
        _savedNote = noteText ?? string.Empty;
        if (QuickNoteOverlay.Visibility != Visibility.Visible)
        {
            QuickNoteBox.Text = _savedNote;
        }
        NoteToggleIcon.Stroke = (Brush)System.Windows.Application.Current.FindResource(
            string.IsNullOrWhiteSpace(_savedNote) ? "TextMutedBrush" : "ActiveAccentBrush");
        NoteToggleBtn.ToolTip = string.IsNullOrWhiteSpace(_savedNote)
            ? (_lastLoc?.T("Click to write a note") ?? "Click to write a note")
            : _savedNote;
    }

    public void UpdateClockAndCountdown(
        DateTime now,
        string? timeFormat = null,
        DateTime? countdownDate = null,
        string? countdownLabel = null,
        LocalizationService? loc = null)
    {
        loc ??= _lastLoc;
        string clockText = (timeFormat ?? "system").ToLowerInvariant() switch
        {
            "12h" or "12-hour" => now.ToString("h:mm tt", CultureInfo.CurrentCulture),
            "24h" or "24-hour" => now.ToString("HH:mm", CultureInfo.InvariantCulture),
            _ => now.ToString("t", CultureInfo.CurrentCulture)
        };
        WidgetClockText.Text = clockText;
        WidgetClockText.Visibility = Visibility.Visible;

        if (countdownDate.HasValue)
        {
            int days = (countdownDate.Value.Date - now.Date).Days;
            string daysText = days switch
            {
                0 => loc?.T("Today") ?? "Today",
                1 => $"1 {loc?.T("day to go") ?? "day to go"}",
                > 1 => $"{days} {loc?.T("days to go") ?? "days to go"}",
                -1 => $"1 {loc?.T("day ago") ?? "day ago"}",
                _ => $"{Math.Abs(days)} {loc?.T("days ago") ?? "days ago"}"
            };
            WidgetCountdownText.Text = string.IsNullOrWhiteSpace(countdownLabel)
                ? daysText
                : $"{countdownLabel} · {daysText}";
            WidgetCountdownText.Visibility = Visibility.Visible;
        }
        else
        {
            WidgetCountdownText.Visibility = Visibility.Collapsed;
        }
    }

    public void UpdateMetrics(SystemMetricsSnapshot snap, string netText)
    {
        WidgetCpuText.Text = $"{snap.CpuPercent:F0}%";
        WidgetGpuText.Text = $"{snap.GpuPercent:F0}%";
        WidgetRamText.Text = $"{snap.RamPercent:F0}%";
        WidgetNetText.Text = netText;
        UpdateSparkline(CpuSparkline, snap.CpuHistory);
        UpdateSparkline(GpuSparkline, snap.GpuHistory);
        UpdateSparkline(RamSparkline, snap.RamHistory);
    }

    public void UpdateWeather(WeatherSnapshot w)
    {
        WeatherTempText.Text = $"{w.Temp}{w.UnitSymbol}";
        WeatherCondText.Text = w.Condition;
        WeatherHiLoText.Text = $"H {w.High}°  L {w.Low}°";
    }

    public void UpdateTimer(int remainingSeconds, int focusMinutes, int breakMinutes, bool running)
    {
        TimerText.Text = $"{remainingSeconds / 60:00}:{remainingSeconds % 60:00}";
        TimerSubText.Text = $"{focusMinutes} + {breakMinutes} min";
        TimerToggleIcon.Data = (Geometry)System.Windows.Application.Current.FindResource(running ? "Lucide_Pause" : "Lucide_Play");
    }

    private static void UpdateSparkline(System.Windows.Shapes.Polyline line, IReadOnlyList<double> values)
    {
        var pts = new PointCollection();
        const double w = 135;
        const double h = 14;
        for (int i = 0; i < values.Count; i++)
        {
            double x = i * (w / Math.Max(1, values.Count - 1));
            double y = h - (Math.Clamp(values[i], 0, 100) / 100.0) * (h - 2) - 1;
            pts.Add(new System.Windows.Point(x, y));
        }
        line.Points = pts;
    }

    private void NoteToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        bool opening = QuickNoteOverlay.Visibility != Visibility.Visible;
        if (opening)
        {
            QuickNoteBox.Text = _savedNote;
            QuickNoteOverlay.Visibility = Visibility.Visible;
            QuickNoteBox.Focus();
            QuickNoteBox.CaretIndex = QuickNoteBox.Text.Length;
        }
        else
        {
            SaveAndCloseNote();
        }
    }

    private void QuickNoteSaveBtn_Click(object sender, RoutedEventArgs e) => SaveAndCloseNote();

    private void QuickNoteCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        QuickNoteBox.Text = _savedNote;
        QuickNoteOverlay.Visibility = Visibility.Collapsed;
    }

    private void QuickNoteBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            QuickNoteBox.Text = _savedNote;
            QuickNoteOverlay.Visibility = Visibility.Collapsed;
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            SaveAndCloseNote();
        }
    }

    private void SaveAndCloseNote()
    {
        _savedNote = QuickNoteBox.Text ?? string.Empty;
        QuickNoteOverlay.Visibility = Visibility.Collapsed;
        NoteToggleIcon.Stroke = (Brush)System.Windows.Application.Current.FindResource(
            string.IsNullOrWhiteSpace(_savedNote) ? "TextMutedBrush" : "ActiveAccentBrush");
        NoteToggleBtn.ToolTip = string.IsNullOrWhiteSpace(_savedNote)
            ? (_lastLoc?.T("Click to write a note") ?? "Click to write a note")
            : _savedNote;
        NoteSaved?.Invoke(this, _savedNote);
    }

    private void TimerToggleBtn_Click(object sender, RoutedEventArgs e) => TimerToggleRequested?.Invoke(this, EventArgs.Empty);
    private void TimerMinusBtn_Click(object sender, RoutedEventArgs e) => TimerMinusRequested?.Invoke(this, EventArgs.Empty);
    private void TimerPlusBtn_Click(object sender, RoutedEventArgs e) => TimerPlusRequested?.Invoke(this, EventArgs.Empty);
    private void CenterBellBtn_Click(object sender, RoutedEventArgs e) => OpenNotificationsRequested?.Invoke(this, EventArgs.Empty);
}
