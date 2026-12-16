using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Core.Settings;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class WidgetsPanelView : UserControl
{
    private double _timerRingSize = 68.0;
    private double _timerRingStroke = 4.5;

    private string _savedNote = string.Empty;
    private LocalizationService? _lastLoc;
    private int _lastRemainingSeconds = -1;
    private int _lastFocusMinutes = -1;
    private int _lastBreakMinutes = 5;
    private bool _lastRunning;
    private bool _inBreakPhase;
    private bool _isNoteOverlayOpen;
    private string _widgetSize = "Balanced";

    public event EventHandler? OpenNotificationsRequested;
    public event EventHandler? TimerToggleRequested;
    public event EventHandler? TimerMinusRequested;
    public event EventHandler? TimerPlusRequested;
    public event EventHandler<string>? NoteSaved;
    public event EventHandler<string>? WidgetSizeChanged;

    public WidgetsPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (Content is not System.Windows.Controls.Panel root) return;

        if (e.NewValue is true)
        {
            SmoothReveal.StaggerChildren(root, stepMs: 22, maxTotalStaggerMs: 90, durationMs: 220, offsetY: 10.0, startScale: 0.96);
            if (CalWeekStrip.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(CalWeekStrip, stepMs: 12, maxTotalStaggerMs: 72, durationMs: 190, offsetY: 5.0, startScale: 0.94);
            }
        }
        else
        {
            SmoothReveal.SnapChildren(root);
            SmoothReveal.SnapChildren(CalWeekStrip);
            if (!_isNoteOverlayOpen && QuickNoteOverlay.Visibility == Visibility.Visible)
            {
                SmoothReveal.SnapVisible(QuickNoteOverlay);
                QuickNoteOverlay.Visibility = Visibility.Collapsed;
            }
        }
    }

    public void ApplyWidgetOptions(NotchSettings settings, LocalizationService loc)
    {
        _lastLoc = loc;
        string mode = NormalizeWidgetSize(settings.WidgetSize);
        _widgetSize = mode;

        SizeCompactBtn.Tag = mode == "Compact" ? "Active" : null;
        SizeBalancedBtn.Tag = mode == "Balanced" ? "Active" : null;
        SizeLargeBtn.Tag = mode == "Large" ? "Active" : null;
        SizeCompactBtn.ToolTip = loc.T("Compact");
        SizeBalancedBtn.ToolTip = loc.T("Balanced");
        SizeLargeBtn.ToolTip = loc.T("Large");

        bool showDate = settings.ShowDateWidget;
        bool showTimer = settings.ShowTimerWidget;
        bool showWeather = settings.ShowWeatherWidget;
        bool showStats = settings.ShowStatsWidget;

        DateCard.Visibility = showDate ? Visibility.Visible : Visibility.Collapsed;
        TimerCard.Visibility = showTimer ? Visibility.Visible : Visibility.Collapsed;
        WeatherCardHost.Visibility = showWeather ? Visibility.Visible : Visibility.Collapsed;
        StatsCard.Visibility = showStats ? Visibility.Visible : Visibility.Collapsed;

        bool anyTop = showDate || showTimer;
        bool anyBottom = showWeather || showStats;
        AllWidgetsHiddenText.Text = loc.T("All widgets are turned off");
        AllWidgetsHiddenText.Visibility = (!anyTop && !anyBottom) ? Visibility.Visible : Visibility.Collapsed;

        // Relative ratios per size option
        var (colLeftStar, colRightStar, rowTopStar, rowBottomStar, gapPx) = mode switch
        {
            "Compact" => (1.02, 0.98, 1.00, 1.00, 7.0),
            "Large" => (1.20, 0.96, 1.15, 0.85, 8.0),
            _ => (1.14, 0.98, 1.08, 0.92, 8.0)
        };

        RowTopDef.Height = anyTop ? new GridLength(rowTopStar, GridUnitType.Star) : new GridLength(0);
        RowGapDef.Height = (anyTop && anyBottom) ? new GridLength(gapPx) : new GridLength(0);
        RowBottomDef.Height = anyBottom ? new GridLength(rowBottomStar, GridUnitType.Star) : new GridLength(0);

        bool needSplitCols = (showDate && showTimer) || (showWeather && showStats);
        if (needSplitCols)
        {
            ColLeftDef.Width = new GridLength(colLeftStar, GridUnitType.Star);
            ColGapDef.Width = new GridLength(gapPx);
            ColRightDef.Width = new GridLength(colRightStar, GridUnitType.Star);
        }
        else
        {
            ColLeftDef.Width = new GridLength(1, GridUnitType.Star);
            ColGapDef.Width = new GridLength(0);
            ColRightDef.Width = new GridLength(0);
        }

        // Dynamic column span expansion so hidden tiles leave no empty holes
        PlaceCard(DateCard, 0, 0, showTimer ? 1 : (needSplitCols ? 3 : 1));
        PlaceCard(TimerCard, 0, showDate ? 2 : 0, showDate ? 1 : (needSplitCols ? 3 : 1));
        PlaceCard(WeatherCardHost, 2, 0, showStats ? 1 : (needSplitCols ? 3 : 1));
        PlaceCard(StatsCard, 2, showWeather ? 2 : 0, showWeather ? 1 : (needSplitCols ? 3 : 1));

        // Position enlarged center bell button proportionally near the grid split intersection
        bool showCenterBell = anyTop && anyBottom;
        CenterBellBtn.Visibility = showCenterBell ? Visibility.Visible : Visibility.Collapsed;
        if (needSplitCols && showCenterBell)
        {
            double bellShiftX = ((colLeftStar - colRightStar) / Math.Max(0.2, colLeftStar + colRightStar)) * 115.0;
            double bellShiftY = ((rowTopStar - rowBottomStar) / Math.Max(0.2, rowTopStar + rowBottomStar)) * 45.0;
            CenterBellBtn.RenderTransform = new TranslateTransform(Math.Round(bellShiftX), Math.Round(bellShiftY));
        }

        // Proportional fonts, paddings & radial ring sizing per size mode
        switch (mode)
        {
            case "Compact":
                _timerRingSize = 54.0;
                _timerRingStroke = 4.0;
                CalDayNum.FontSize = 19;
                CalDayName.FontSize = 9.5;
                CalMonthName.FontSize = 9;
                TimerText.FontSize = 11.5;
                FocusTitleText.FontSize = 11.5;
                TimerSubText.FontSize = 9.5;
                WeatherTempText.FontSize = 22;
                WeatherCondText.FontSize = 11;
                WeatherHiLoText.FontSize = 9.5;
                DateCard.Padding = new Thickness(10, 7, 16, 6);
                TimerCard.Padding = new Thickness(14, 6, 10, 6);
                StatsCard.Padding = new Thickness(14, 6, 10, 6);
                break;

            case "Large":
                _timerRingSize = 64.0;
                _timerRingStroke = 4.8;
                CalDayNum.FontSize = 26;
                CalDayName.FontSize = 11;
                CalMonthName.FontSize = 10.5;
                TimerText.FontSize = 13;
                FocusTitleText.FontSize = 13;
                TimerSubText.FontSize = 10.5;
                WeatherTempText.FontSize = 29;
                WeatherCondText.FontSize = 12.5;
                WeatherHiLoText.FontSize = 10.5;
                DateCard.Padding = new Thickness(13, 10, 18, 9);
                TimerCard.Padding = new Thickness(14, 8, 10, 8);
                StatsCard.Padding = new Thickness(15, 8, 10, 8);
                break;

            default: // Balanced
                _timerRingSize = 64.0;
                _timerRingStroke = 4.5;
                CalDayNum.FontSize = 23;
                CalDayName.FontSize = 10.5;
                CalMonthName.FontSize = 10;
                TimerText.FontSize = 12.5;
                FocusTitleText.FontSize = 12.5;
                TimerSubText.FontSize = 10.5;
                WeatherTempText.FontSize = 26;
                WeatherCondText.FontSize = 12;
                WeatherHiLoText.FontSize = 10.5;
                DateCard.Padding = new Thickness(12, 9, 18, 8);
                TimerCard.Padding = new Thickness(15, 8, 11, 8);
                StatsCard.Padding = new Thickness(16, 8, 11, 7);
                break;
        }

        TimerRingHost.Width = _timerRingSize;
        TimerRingHost.Height = _timerRingSize;
        TimerTrackEllipse.Width = _timerRingSize;
        TimerTrackEllipse.Height = _timerRingSize;
        TimerTrackEllipse.StrokeThickness = _timerRingStroke;
        TimerProgressArc.Width = _timerRingSize;
        TimerProgressArc.Height = _timerRingSize;
        TimerProgressArc.StrokeThickness = _timerRingStroke;

        if (_lastFocusMinutes > 0 && _lastRemainingSeconds >= 0)
        {
            UpdateTimer(_lastRemainingSeconds, _lastFocusMinutes, _lastBreakMinutes, _lastRunning);
        }
    }

    private static string NormalizeWidgetSize(string? size)
    {
        if (string.Equals(size, "Compact", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(size, "S", StringComparison.OrdinalIgnoreCase))
        {
            return "Compact";
        }

        if (string.Equals(size, "Large", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(size, "L", StringComparison.OrdinalIgnoreCase))
        {
            return "Large";
        }

        return "Balanced";
    }

    private static void PlaceCard(UIElement card, int row, int col, int colSpan)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, col);
        Grid.SetColumnSpan(card, Math.Max(1, colSpan));
    }

    private void WidgetSizeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        string next = NormalizeWidgetSize(btn.Tag as string ?? btn.Content?.ToString());
        if (string.Equals(next, _widgetSize, StringComparison.Ordinal)) return;
        _widgetSize = next;
        WidgetSizeChanged?.Invoke(this, next);
    }

    public void BuildCalendar(Brush accentBrush, LocalizationService loc)
    {
        _lastLoc = loc;
        FocusTitleText.Text = _inBreakPhase ? loc.T("Break") : loc.T("Focus timer");
        CenterBellBtn.ToolTip = loc.T("Notifications");
        QuickNoteTitleText.Text = loc.T("Note");
        QuickNoteSaveBtn.Content = loc.T("Done");
        QuickNoteCloseBtn.Content = loc.T("Cancel");
        NoteToggleBtn.ToolTip = string.IsNullOrWhiteSpace(_savedNote) ? loc.T("Click to write a note") : _savedNote;

        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        CalDayNum.Text = now.Day.ToString(culture);
        CalDayName.Text = now.ToString("ddd", culture).ToUpperInvariant();
        CalMonthName.Text = now.ToString("MMM", culture).ToUpperInvariant();
        int week = culture.Calendar.GetWeekOfYear(now, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Sunday);
        CalWeekLabel.Text = $"W{week}";
        CalWeekLabel.ToolTip = loc.T("Week {0}", week);

        CalWeekStrip.Children.Clear();
        var startOfWeek = now.Date.AddDays(-(int)now.DayOfWeek);

        for (int i = 0; i < 7; i++)
        {
            var d = startOfWeek.AddDays(i);
            bool today = d.Date == now.Date;

            var box = new Border
            {
                Background = today ? accentBrush : Brushes.Transparent,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Padding = new Thickness(0, 3.5, 0, 3.5)
            };
            if (today)
            {
                box.SetResourceReference(Border.BackgroundProperty, "ActiveAccentBrush");
            }

            var sp = new StackPanel
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            string dayAbbr = d.ToString("ddd", culture);
            string dayInitial = dayAbbr.Length > 0 ? dayAbbr[..1].ToUpperInvariant() : string.Empty;

            var dayLetterText = new TextBlock
            {
                Text = dayInitial,
                FontSize = 9.5,
                FontWeight = today ? FontWeights.SemiBold : FontWeights.Medium,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            dayLetterText.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
            dayLetterText.SetResourceReference(TextBlock.ForegroundProperty, today ? "TextInverseBrush" : "TextSubtleBrush");

            var dayNumberText = new TextBlock
            {
                Text = d.Day.ToString(culture),
                FontSize = 11.5,
                Margin = new Thickness(0, 1, 0, 0),
                FontWeight = today ? FontWeights.Bold : FontWeights.SemiBold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            dayNumberText.SetResourceReference(TextBlock.FontFamilyProperty, "ActiveUiFont");
            dayNumberText.SetResourceReference(TextBlock.ForegroundProperty, today ? "TextInverseBrush" : "TextSecondaryBrush");

            sp.Children.Add(dayLetterText);
            sp.Children.Add(dayNumberText);
            box.Child = sp;
            CalWeekStrip.Children.Add(box);
        }
    }

    public void SetNoteText(string? noteText)
    {
        _savedNote = noteText ?? string.Empty;
        if (!_isNoteOverlayOpen)
        {
            QuickNoteBox.Text = _savedNote;
        }
        RefreshNoteIndicators();
    }

    public void UpdateClockAndCountdown(
        DateTime now,
        string? timeFormat = null,
        DateTime? countdownDate = null,
        string? countdownLabel = null,
        LocalizationService? loc = null,
        bool showAmPm = true,
        bool showSeconds = false,
        string? dateFormat = null)
    {
        loc ??= _lastLoc;
        bool use24h = string.Equals(timeFormat, "24h", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(timeFormat, "24-hour", StringComparison.OrdinalIgnoreCase) ||
                      (!string.Equals(timeFormat, "12h", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(timeFormat, "12-hour", StringComparison.OrdinalIgnoreCase) &&
                       !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t'));

        string pattern = use24h
            ? (showSeconds ? "HH:mm:ss" : "HH:mm")
            : (showAmPm ? (showSeconds ? "h:mm:ss tt" : "h:mm tt") : (showSeconds ? "h:mm:ss" : "h:mm"));
        string clockText = now.ToString(pattern, CultureInfo.CurrentCulture);
        WidgetClockText.Text = clockText;
        if (WidgetClockBadge.Visibility != Visibility.Visible)
        {
            SmoothReveal.ShowAnimated(WidgetClockBadge, 180, offsetY: 4.0, startScale: 0.94, allowHitTest: false);
        }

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
            if (WidgetCountdownBadge.Visibility != Visibility.Visible)
            {
                SmoothReveal.ShowAnimated(WidgetCountdownBadge, 180, offsetY: 4.0, startScale: 0.94, allowHitTest: false);
            }
        }
        else if (WidgetCountdownBadge.Visibility == Visibility.Visible)
        {
            SmoothReveal.HideAnimated(WidgetCountdownBadge, 140, offsetY: 2.0, endScale: 0.94);
        }

        RefreshNotePreviewVisibility();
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
        WeatherCondText.Text = _lastLoc?.T(w.Condition) ?? w.Condition;
        WeatherHiLoText.Text = _lastLoc is not null
            ? _lastLoc.T("H {0}°  L {1}°", w.High, w.Low)
            : $"H {w.High}°  L {w.Low}°";

        string iconKey = w.Condition switch
        {
            "Clear" or "Sunny" => "Lucide_Sun",
            "Thunderstorm" or "Storm" => "Lucide_Zap",
            _ => "Lucide_CloudMoon"
        };
        if (System.Windows.Application.Current.TryFindResource(iconKey) is Geometry iconGeo)
        {
            WeatherIconPath.Data = iconGeo;
        }
    }

    public void UpdateTimer(int remainingSeconds, int focusMinutes, int breakMinutes, bool running)
    {
        int safeRemaining = Math.Max(0, remainingSeconds);
        int focusTotalSeconds = Math.Max(1, focusMinutes) * 60;
        int breakTotalSeconds = Math.Max(1, breakMinutes) * 60;

        if (_lastFocusMinutes != -1 && _lastFocusMinutes != focusMinutes)
        {
            _inBreakPhase = false;
        }
        else if (_lastRemainingSeconds >= 0 &&
                 _lastRemainingSeconds <= 1 &&
                 running &&
                 breakMinutes > 0 &&
                 safeRemaining == breakTotalSeconds &&
                 (focusMinutes != breakMinutes || !_inBreakPhase))
        {
            _inBreakPhase = true;
        }
        else if (safeRemaining > breakTotalSeconds || (!running && safeRemaining == focusTotalSeconds))
        {
            _inBreakPhase = false;
        }

        _lastRemainingSeconds = safeRemaining;
        _lastFocusMinutes = focusMinutes;
        _lastBreakMinutes = breakMinutes;
        _lastRunning = running;

        int phaseTotalSeconds = _inBreakPhase ? breakTotalSeconds : focusTotalSeconds;
        double progress = Math.Clamp((double)safeRemaining / Math.Max(1, phaseTotalSeconds), 0.0, 1.0);

        TimerText.Text = $"{safeRemaining / 60:00}:{safeRemaining % 60:00}";
        TimerSubText.Text = $"{focusMinutes} + {breakMinutes} min";
        FocusTitleText.Text = _inBreakPhase
            ? (_lastLoc?.T("Break") ?? "Break")
            : (_lastLoc?.T("Focus timer") ?? "Focus timer");

        if (System.Windows.Application.Current.TryFindResource(running ? "Lucide_Pause" : "Lucide_Play") is Geometry toggleGeo)
        {
            TimerToggleIcon.Data = toggleGeo;
        }
        TimerToggleBtn.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, running ? "ActiveAccentBrush" : "WhitePillBgBrush");

        TimerProgressArc.Data = BuildProgressArcGeometry(progress, _timerRingSize, _timerRingStroke);
    }

    private static Geometry? BuildProgressArcGeometry(double progress, double size, double strokeThickness)
    {
        if (progress <= 0.001)
        {
            return null;
        }

        double center = size / 2.0;
        double radius = (size - strokeThickness) / 2.0;

        if (progress >= 0.9999)
        {
            var full = new EllipseGeometry(new System.Windows.Point(center, center), radius, radius);
            full.Freeze();
            return full;
        }

        double startAngle = -Math.PI / 2.0;
        double endAngle = startAngle + progress * 2.0 * Math.PI;
        var startPoint = new System.Windows.Point(center, center - radius);
        var endPoint = new System.Windows.Point(
            center + radius * Math.Cos(endAngle),
            center + radius * Math.Sin(endAngle));

        var segment = new ArcSegment(
            endPoint,
            new System.Windows.Size(radius, radius),
            0.0,
            progress > 0.5,
            SweepDirection.Clockwise,
            true);
        var figure = new PathFigure
        {
            StartPoint = startPoint,
            IsClosed = false
        };
        figure.Segments.Add(segment);

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }

    private static void UpdateSparkline(System.Windows.Shapes.Polyline line, IReadOnlyList<double> values)
    {
        var pts = new PointCollection();
        double w = line.ActualWidth > 20 ? line.ActualWidth : 132.0;
        const double h = 14.0;
        for (int i = 0; i < values.Count; i++)
        {
            double x = i * (w / Math.Max(1, values.Count - 1));
            double y = h - (Math.Clamp(values[i], 0, 100) / 100.0) * (h - 2) - 1;
            pts.Add(new System.Windows.Point(x, y));
        }
        line.Points = pts;
    }

    private void RefreshNoteIndicators()
    {
        bool hasNote = !string.IsNullOrWhiteSpace(_savedNote);
        NoteToggleIcon.SetResourceReference(
            System.Windows.Shapes.Shape.StrokeProperty,
            hasNote ? "ActiveAccentBrush" : "TextMutedBrush");
        bool dotWasVisible = NoteActiveDot.Visibility == Visibility.Visible;
        if (hasNote && !dotWasVisible)
        {
            SmoothReveal.ShowAnimated(NoteActiveDot, 170, offsetY: 0, startScale: 0.5, allowHitTest: false);
        }
        else if (!hasNote && dotWasVisible)
        {
            SmoothReveal.HideAnimated(NoteActiveDot, 140, offsetY: 0, endScale: 0.5);
        }
        NoteToggleBtn.ToolTip = hasNote
            ? _savedNote
            : (_lastLoc?.T("Click to write a note") ?? "Click to write a note");

        string preview = string.Empty;
        if (hasNote)
        {
            preview = _savedNote
                .Replace("\r\n", "\n")
                .Split('\n')
                .Select(line => line.Trim())
                .FirstOrDefault(line => !string.IsNullOrEmpty(line)) ?? string.Empty;
        }
        NotePreviewText.Text = preview;
        RefreshNotePreviewVisibility();
    }

    private void RefreshNotePreviewVisibility()
    {
        bool showPreview = !string.IsNullOrWhiteSpace(NotePreviewText.Text) &&
                           WidgetCountdownBadge.Visibility != Visibility.Visible;
        bool wasVisible = NotePreviewPill.Visibility == Visibility.Visible;
        if (showPreview && !wasVisible)
        {
            SmoothReveal.ShowAnimated(NotePreviewPill, 180, offsetY: 4.0, startScale: 0.94);
        }
        else if (!showPreview && wasVisible)
        {
            SmoothReveal.HideAnimated(NotePreviewPill, 140, offsetY: 3.0, endScale: 0.94);
        }
    }

    private void OpenQuickNoteEditor()
    {
        _isNoteOverlayOpen = true;
        QuickNoteBox.Text = _savedNote;
        SmoothReveal.ShowAnimated(QuickNoteOverlay, durationMs: 215, offsetY: 12.0, startScale: 0.94);
        Dispatcher.InvokeAsync(() =>
        {
            QuickNoteBox.Focus();
            QuickNoteBox.CaretIndex = QuickNoteBox.Text.Length;
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void CloseQuickNoteEditor()
    {
        _isNoteOverlayOpen = false;
        SmoothReveal.HideAnimated(QuickNoteOverlay, durationMs: 165, offsetY: 10.0, endScale: 0.95);
    }

    private void NoteToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_isNoteOverlayOpen)
        {
            OpenQuickNoteEditor();
        }
        else
        {
            SaveAndCloseNote();
        }
    }

    private void NotePreviewPill_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenQuickNoteEditor();
    }

    private void QuickNoteSaveBtn_Click(object sender, RoutedEventArgs e) => SaveAndCloseNote();

    private void QuickNoteCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        QuickNoteBox.Text = _savedNote;
        CloseQuickNoteEditor();
    }

    private void QuickNoteBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            QuickNoteBox.Text = _savedNote;
            CloseQuickNoteEditor();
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
        CloseQuickNoteEditor();
        RefreshNoteIndicators();
        NoteSaved?.Invoke(this, _savedNote);
    }

    private void TimerToggleBtn_Click(object sender, RoutedEventArgs e) => TimerToggleRequested?.Invoke(this, EventArgs.Empty);
    private void TimerMinusBtn_Click(object sender, RoutedEventArgs e) => TimerMinusRequested?.Invoke(this, EventArgs.Empty);
    private void TimerPlusBtn_Click(object sender, RoutedEventArgs e) => TimerPlusRequested?.Invoke(this, EventArgs.Empty);
    private void CenterBellBtn_Click(object sender, RoutedEventArgs e) => OpenNotificationsRequested?.Invoke(this, EventArgs.Empty);
}
