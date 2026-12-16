using System.Windows;
using System.Windows.Controls;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class AgentsPanelView : UserControl
{
    public AgentsPanelView()
    {
        InitializeComponent();
    }

    public void Refresh(IReadOnlyList<AgentActivityItem> active, LocalizationService loc)
    {
        AgentsCountText.Text = loc.T("{0} working", active.Count);
        EmptyTitleText.Text = loc.T("No agents running");
        EmptySubText.Text = loc.T("Connect an agent in Settings, under AI agents.");

        bool empty = active.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        AgentsScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        AgentsListPanel.Children.Clear();

        var bg = (Brush)System.Windows.Application.Current.FindResource("AgentCardBgBrush");
        var border = (Brush)System.Windows.Application.Current.FindResource("AgentCardBorderBrush");
        var white = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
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
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = ag.Workspace, Foreground = white, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            left.Children.Add(new TextBlock { Text = $"{ag.Name} · {ag.Status}", Foreground = statusBlue, FontSize = 11.5 });
            grid.Children.Add(left);

            var right = new TextBlock { Text = ag.ElapsedLabel, Foreground = muted, FontFamily = mono, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            row.Child = grid;
            AgentsListPanel.Children.Add(row);
        }
    }
}
