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
        AgentsCountText.Text = loc.T("{0} working", active.Count);
        EmptyTitleText.Text = loc.T("No agents running");
        EmptySubText.Text = loc.T("Connect an agent in Settings, under AI agents.");
        RefreshAgentsBtn.Content = loc.T("Refresh");
        OpenAgentsSettingsBtn.Content = loc.T("AI agents");

        bool empty = active.Count == 0;
        // Exclude ElapsedLabel from signature so 1-second tick updates never re-animate or flicker cards.
        string sig = string.Join("|", active.Select(a => $"{a.Name}:{a.Workspace}:{a.Status}:{a.WindowHwnd}"));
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
        var mono = (FontFamily)System.Windows.Application.Current.FindResource("ActiveMonoFont");

        foreach (var ag in active)
        {
            var row = new Border
            {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = cardRadius,
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = ag.WindowHwnd != IntPtr.Zero ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                ToolTip = ag.WindowHwnd != IntPtr.Zero ? $"{ag.Name} — click to focus window" : $"{ag.Name} · {ag.Status}"
            };

            if (ag.WindowHwnd != IntPtr.Zero)
            {
                IntPtr hwnd = ag.WindowHwnd;
                row.MouseEnter += (_, _) => row.Background = hoverBg;
                row.MouseLeave += (_, _) => row.Background = bg;
                row.MouseLeftButtonUp += (_, _) => FocusAgentWindowRequested?.Invoke(this, hwnd);
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = accent,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(dot);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = ag.Workspace,
                Foreground = white,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            left.Children.Add(new TextBlock
            {
                Text = $"{ag.Name} · {ag.Status}",
                Foreground = statusBlue,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(left, 1);
            grid.Children.Add(left);

            var elapsedText = new TextBlock
            {
                Text = ag.ElapsedLabel,
                Foreground = muted,
                FontFamily = mono,
                FontSize = 11
            };
            _elapsedLabels.Add(elapsedText);

            var right = new Border
            {
                Background = (Brush)System.Windows.Application.Current.FindResource("PillBgBrush"),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Child = elapsedText
            };
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            row.Child = grid;
            AgentsListPanel.Children.Add(row);
        }

        if (IsVisible && IsLoaded)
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

    private void RefreshAgentsBtn_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);
    private void OpenAgentsSettingsBtn_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
