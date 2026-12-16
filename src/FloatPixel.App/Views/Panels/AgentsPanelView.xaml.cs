using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class AgentsPanelView : UserControl
{
    private readonly List<TextBlock> _elapsedLabels = new();
    private string _lastStructureSignature = string.Empty;
    private bool _wasEmpty = true;

    public event EventHandler? RefreshRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler<IntPtr>? FocusAgentWindowRequested;

    public AgentsPanelView()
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
            else if (AgentsListPanel.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(
                    AgentsListPanel,
                    stepMs: 22,
                    maxTotalStaggerMs: 130,
                    durationMs: 220,
                    offsetY: 10.0,
                    startScale: 0.96);
            }
        }
        else
        {
            SmoothReveal.SnapVisible(EmptyState);
            SmoothReveal.SnapChildren(AgentsListPanel);
        }
    }

    public void Refresh(IReadOnlyList<AgentActivityItem> active, LocalizationService loc)
    {
        int workingCount = active.Count(a => a.State == AgentState.Working);
        int waitingCount = active.Count(a => a.State == AgentState.Waiting);
        AgentsCountText.Text = workingCount > 0
            ? loc.T("{0} working", workingCount)
            : active.Count > 0 ? loc.T("{0} sessions, all quiet", active.Count) : loc.T("{0} working", 0);
        AgentsWaitingBadge.Visibility = waitingCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        AgentsWaitingText.Text = waitingCount == 1 ? loc.T("Needs you") : $"{waitingCount} · {loc.T("Needs you")}";

        EmptyTitleText.Text = loc.T("No agents running");
        EmptySubText.Text = loc.T("Start Claude Code, Codex, Antigravity or Hermes and it shows up here.");
        RefreshAgentsBtn.Content = loc.T("Refresh");
        OpenAgentsSettingsBtn.Content = loc.T("AI agents");
        ConnectHooksBtn.Content = loc.T("Connect");

        bool empty = active.Count == 0;
        // Include live action & counters so instant step transitions update immediately in-place.
        string sig = string.Join("|", active.Select(a =>
            $"{a.Name}:{a.Workspace}:{a.State}:{a.CurrentAction}:{a.EditedCount}:{a.ReadCount}:{a.CommandCount}:{a.SearchCount}:{a.WindowHwnd}"));
        bool structureChanged = !string.Equals(sig, _lastStructureSignature, StringComparison.Ordinal);
        bool stateChanged = _wasEmpty != empty;

        if (!structureChanged && !stateChanged && !empty && _elapsedLabels.Count == active.Count)
        {
            for (int i = 0; i < active.Count; i++)
            {
                _elapsedLabels[i].Text = active[i].ElapsedLabel;
            }
            return;
        }

        if (!structureChanged && !stateChanged && empty)
        {
            return;
        }

        _lastStructureSignature = sig;
        _wasEmpty = empty;

        if (IsVisible && IsLoaded && stateChanged)
        {
            SmoothReveal.CrossSwap(
                empty ? AgentsScroll : EmptyState,
                empty ? EmptyState : AgentsScroll,
                durationMs: 200,
                offsetY: 8.0);
        }
        else
        {
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            AgentsScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!IsVisible || !IsLoaded)
            {
                SmoothReveal.SnapVisible(EmptyState);
                SmoothReveal.SnapVisible(AgentsScroll);
            }
        }

        AgentsListPanel.Children.Clear();
        _elapsedLabels.Clear();

        if (empty) return;

        var bg = (Brush)System.Windows.Application.Current.FindResource("CardSurfaceBrush");
        var hoverBg = (Brush)System.Windows.Application.Current.FindResource("TileHoverBrush");
        var border = (Brush)System.Windows.Application.Current.FindResource("AgentCardBorderBrush");
        var cardRadius = (CornerRadius)System.Windows.Application.Current.FindResource("RadiusCard");
        var white = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var accent = (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");
        var statusBlue = (Brush)System.Windows.Application.Current.FindResource("AgentStatusBlueBrush");
        var muted = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var subtle = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var mono = (FontFamily)System.Windows.Application.Current.FindResource("ActiveMonoFont");

        foreach (var ag in active)
        {
            Brush stateDotBrush = ag.State switch
            {
                AgentState.Waiting => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B)),
                AgentState.Error => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44)),
                AgentState.Done => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x71, 0x71, 0x7A)),
                _ => accent
            };

            Brush actionFg = ag.State switch
            {
                AgentState.Waiting => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFC, 0xD3, 0x4D)),
                AgentState.Error => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFC, 0xA5, 0xA5)),
                AgentState.Done => muted,
                _ => statusBlue
            };

            var row = new Border
            {
                Background = bg,
                BorderBrush = ag.State == AgentState.Waiting
                    ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x70, 0xF5, 0x9E, 0x0B))
                    : border,
                BorderThickness = new Thickness(1),
                CornerRadius = cardRadius,
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = ag.WindowHwnd != IntPtr.Zero ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                ToolTip = ag.WindowHwnd != IntPtr.Zero
                    ? $"{ag.Name} — {loc.T("Open its window")}"
                    : $"{ag.Name} · {loc.T(ag.Status)}"
            };

            if (ag.WindowHwnd != IntPtr.Zero)
            {
                IntPtr hwnd = ag.WindowHwnd;
                row.MouseEnter += (_, _) => row.Background = hoverBg;
                row.MouseLeave += (_, _) => row.Background = bg;
                row.MouseLeftButtonUp += (_, _) => FocusAgentWindowRequested?.Invoke(this, hwnd);
            }

            var outer = new StackPanel();

            // Row 1: State Dot + Workspace + Agent Badge | State Label + Timer
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = stateDotBrush,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            topGrid.Children.Add(dot);

            var titleWrap = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleWrap.Children.Add(new TextBlock
            {
                Text = ag.Workspace,
                Foreground = white,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                MaxWidth = 175,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleWrap.Children.Add(new Border
            {
                Background = (Brush)System.Windows.Application.Current.FindResource("PillBgBrush"),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = ag.Name,
                    Foreground = muted,
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium
                }
            });
            Grid.SetColumn(titleWrap, 1);
            topGrid.Children.Add(titleWrap);

            var rightMeta = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(rightMeta, 2);

            rightMeta.Children.Add(new TextBlock
            {
                Text = loc.T(ag.Status),
                Foreground = actionFg,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            });

            var elapsedText = new TextBlock
            {
                Text = ag.ElapsedLabel,
                Foreground = muted,
                FontFamily = mono,
                FontSize = 11
            };
            _elapsedLabels.Add(elapsedText);

            rightMeta.Children.Add(new Border
            {
                Background = (Brush)System.Windows.Application.Current.FindResource("PillBgBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 2.5, 7, 2.5),
                Child = elapsedText
            });
            topGrid.Children.Add(rightMeta);
            outer.Children.Add(topGrid);

            // Row 2: Instant live tool/step action line
            string actionDisplay = !string.IsNullOrWhiteSpace(ag.CurrentAction)
                ? ag.CurrentAction
                : loc.T(ag.Status);
            var actionRow = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Margin = new Thickness(17, 5, 0, 0)
            };
            string toolIconKey = ag.ToolKind switch
            {
                AgentToolKind.Searching => "Lucide_Search",
                AgentToolKind.Web => "Lucide_Globe",
                AgentToolKind.Asking => "Lucide_Message",
                _ => "Lucide_Terminal"
            };
            if (System.Windows.Application.Current.TryFindResource(toolIconKey) is Geometry tGeo)
            {
                actionRow.Children.Add(new System.Windows.Shapes.Path
                {
                    Width = 11,
                    Height = 11,
                    Stretch = Stretch.Uniform,
                    Stroke = actionFg,
                    StrokeThickness = 1.75,
                    Data = tGeo,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            actionRow.Children.Add(new TextBlock
            {
                Text = actionDisplay,
                Foreground = actionFg,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                MaxWidth = 390,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            outer.Children.Add(actionRow);

            // Row 3: Live counters & detail summary (only shown when telemetry/counters exist)
            var metrics = new List<string>(4);
            if (ag.EditedCount > 0) metrics.Add(ag.EditedCount == 1 ? loc.T("Edited {0}", 1) : loc.T("Edited {0} files", ag.EditedCount));
            if (ag.ReadCount > 0) metrics.Add(ag.ReadCount == 1 ? loc.T("1 file read") : loc.T("{0} files read", ag.ReadCount));
            if (ag.CommandCount > 0) metrics.Add(ag.CommandCount == 1 ? loc.T("1 command") : loc.T("{0} commands", ag.CommandCount));
            if (ag.SearchCount > 0) metrics.Add(ag.SearchCount == 1 ? loc.T("1 search") : loc.T("{0} searches", ag.SearchCount));
            if (metrics.Count > 0 || !string.IsNullOrWhiteSpace(ag.SourceTag))
            {
                string counterLine = metrics.Count > 0
                    ? string.Join(" · ", metrics)
                    : ag.DetailLine;
                if (!string.IsNullOrWhiteSpace(ag.SourceTag) && metrics.Count > 0)
                {
                    counterLine = $"{counterLine} · {ag.SourceTag}";
                }
                if (!string.IsNullOrWhiteSpace(counterLine))
                {
                    outer.Children.Add(new TextBlock
                    {
                        Text = counterLine,
                        Foreground = subtle,
                        FontSize = 10.5,
                        Margin = new Thickness(17, 3, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }
            }

            row.Child = outer;
            AgentsListPanel.Children.Add(row);
        }

        if (IsVisible && IsLoaded)
        {
            SmoothReveal.StaggerChildren(
                AgentsListPanel,
                stepMs: 20,
                maxTotalStaggerMs: 120,
                durationMs: 210,
                offsetY: 8.0,
                startScale: 0.97);
        }
    }

    private void RefreshAgentsBtn_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);
    private void OpenAgentsSettingsBtn_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
