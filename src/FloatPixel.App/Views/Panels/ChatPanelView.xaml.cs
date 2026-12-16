using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public sealed record ChatMessageItem(string Author, string ColorHex, string Text);

public partial class ChatPanelView : UserControl
{
    private const int MaxRenderedMessages = 60;

    public event EventHandler? ToggleChatRequested;
    public event EventHandler? ClearRequested;

    public ChatPanelView()
    {
        InitializeComponent();
    }

    public void Refresh(IReadOnlyList<ChatMessageItem> messages, LocalizationService loc)
        => Refresh(messages, loc.T("Latest messages"), messages.Count > 0, messages.Count > 0, loc);

    public void Refresh(
        IReadOnlyList<ChatMessageItem> messages,
        string statusText,
        bool isConnected,
        bool isRunning,
        LocalizationService loc,
        bool hasChannelConfigured = true)
    {
        EmptyTitleText.Text = loc.T("Chat");
        EmptySubText.Text = hasChannelConfigured && (isRunning || isConnected)
            ? loc.T("Messages show up here as they arrive.")
            : loc.T("Add your Twitch or YouTube channel in Settings, under Connections.");
        ToggleChatBtn.Content = loc.T(isRunning ? "Hide chat" : "Show chat");
        ClearChatBtn.Content = loc.T("Clear");

        bool isConnecting = isRunning && !isConnected;
        var resolvedStatus = string.IsNullOrWhiteSpace(statusText)
            ? loc.T(isRunning ? "Connecting to chat…" : "Chat overlay is stopped.")
            : statusText;
        SetStatus(resolvedStatus, isConnected, isConnecting);

        bool empty = messages.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ChatScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        ChatFeedPanel.Children.Clear();

        if (!empty)
        {
            foreach (var msg in messages.TakeLast(MaxRenderedMessages))
            {
                ChatFeedPanel.Children.Add(BuildMessageRow(msg));
            }
            ChatScroll.ScrollToBottom();
        }
    }

    public void SetStatus(string statusText, bool isConnected, bool isConnecting = false)
    {
        ChatStatusText.Text = statusText;
        var pillBg = (Brush)System.Windows.Application.Current.FindResource(isConnected ? "AgentBadgeBgBrush" : "PillBgBrush");
        var dotFill = (Brush)System.Windows.Application.Current.FindResource(
            isConnected ? "AccentGreenBrush" : isConnecting ? "RamLineBrush" : "TextSubtleBrush");
        var textFg = (Brush)System.Windows.Application.Current.FindResource(
            isConnected ? "AgentBadgeFgBrush" : "TextMutedBrush");

        ChatStatusPill.Background = pillBg;
        ChatStatusDot.Fill = dotFill;
        ChatStatusText.Foreground = textFg;
    }

    public void AppendMessage(ChatMessageItem message)
    {
        EmptyState.Visibility = Visibility.Collapsed;
        ChatScroll.Visibility = Visibility.Visible;

        ChatFeedPanel.Children.Add(BuildMessageRow(message));
        while (ChatFeedPanel.Children.Count > MaxRenderedMessages)
        {
            ChatFeedPanel.Children.RemoveAt(0);
        }
        ChatScroll.ScrollToBottom();
    }

    private static Border BuildMessageRow(ChatMessageItem msg)
    {
        var rowBg = (Brush)System.Windows.Application.Current.FindResource("TileSurfaceBrush");
        var bodyFg = (Brush)System.Windows.Application.Current.FindResource("TextSecondaryBrush");
        var defaultAuthorFg = (Brush)System.Windows.Application.Current.FindResource("AgentBadgeFgBrush");
        var authorFg = TryParseBrush(msg.ColorHex) ?? defaultAuthorFg;

        var tb = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = (double)System.Windows.Application.Current.FindResource("FontSizeBase")
        };
        tb.Inlines.Add(new Run(msg.Author)
        {
            Foreground = authorFg,
            FontWeight = FontWeights.SemiBold
        });
        tb.Inlines.Add(new Run($": {msg.Text}")
        {
            Foreground = bodyFg
        });

        return new Border
        {
            Background = rowBg,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 5),
            Child = tb
        };
    }

    private static Brush? TryParseBrush(string? colorHex)
    {
        if (string.IsNullOrWhiteSpace(colorHex)) return null;
        try
        {
            if (ColorConverter.ConvertFromString(colorHex) is Color c)
            {
                var brush = new SolidColorBrush(c);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Fall back to centralized theme brush.
        }
        return null;
    }

    private void ToggleChatBtn_Click(object sender, RoutedEventArgs e) => ToggleChatRequested?.Invoke(this, EventArgs.Empty);
    private void ClearChatBtn_Click(object sender, RoutedEventArgs e) => ClearRequested?.Invoke(this, EventArgs.Empty);
}
