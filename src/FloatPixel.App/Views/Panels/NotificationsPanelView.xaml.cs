using System.Windows;
using System.Windows.Controls;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class NotificationsPanelView : UserControl
{
    public event EventHandler? ClearClicked;

    public NotificationsPanelView()
    {
        InitializeComponent();
    }

    public void Refresh(IReadOnlyList<AppNotificationItem> items, LocalizationService loc)
    {
        HeaderTitle.Text = loc.T("Notifications");
        ClearAllBtn.Content = loc.T("Clear all");
        EmptyTitleText.Text = loc.T("Nothing yet");
        EmptySubText.Text = loc.T("What the island says lands here. Click one to open it.");

        bool empty = items.Count == 0;
        HeaderRow.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        NotificationsScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        NotificationsListPanel.Children.Clear();

        var cardBg = (Brush)System.Windows.Application.Current.FindResource("TileSurfaceBrush");
        var subtleBrush = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var mutedBrush = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");

        foreach (var n in items)
        {
            var b = new Border
            {
                Background = cardBg,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{n.AppName} · {n.TimeLabel}", Foreground = subtleBrush, FontSize = 11 });
            sp.Children.Add(new TextBlock { Text = n.Title, Foreground = primaryBrush, FontWeight = FontWeights.SemiBold, FontSize = 12.5 });
            sp.Children.Add(new TextBlock { Text = n.Body, Foreground = mutedBrush, FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
            b.Child = sp;
            NotificationsListPanel.Children.Add(b);
        }
    }

    private void ClearAllBtn_Click(object sender, RoutedEventArgs e) => ClearClicked?.Invoke(this, EventArgs.Empty);
}
