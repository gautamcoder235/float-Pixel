using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public sealed record ChatMessageItem(string Author, string ColorHex, string Text);

public partial class ChatPanelView : UserControl
{
    private const int MaxRenderedMessages = 60;

    private string _lastFeedSignature = string.Empty;
    private bool _wasEmpty = true;

    public event EventHandler? ToggleChatRequested;
    public event EventHandler? ClearRequested;

    public ChatPanelView()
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
                SmoothReveal.Reveal(EmptyState, 0, 210, offsetY: 8.0, startScale: 0.97);
            }
            else
            {
                AnimateVisibleTailRows();
            }
        }
        else
        {
            SmoothReveal.SnapVisible(EmptyState);
            SmoothReveal.SnapChildren(ChatFeedPanel);
        }
    }

    private void AnimateVisibleTailRows()
    {
        int count = ChatFeedPanel.Children.Count;
        if (count == 0) return;
        int start = Math.Max(0, count - 10);
        var tail = new List<UIElement>(count - start);
        for (int i = start; i < count; i++)
        {
            tail.Add(ChatFeedPanel.Children[i]);
        }
        SmoothReveal.StaggerElements(tail, stepMs: 16, maxTotalStaggerMs: 140, durationMs: 200, offsetY: 8.0, startScale: 0.97);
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
        var lastMsg = empty ? null : messages[^1];
        string feedSig = empty
            ? "empty"
            : $"{messages.Count}:{lastMsg!.Author}:{lastMsg.Text}";
        bool feedChanged = !string.Equals(feedSig, _lastFeedSignature, StringComparison.Ordinal);
        bool stateChanged = _wasEmpty != empty;
        _lastFeedSignature = feedSig;
        _wasEmpty = empty;

        if (IsVisible && IsLoaded && stateChanged)
        {
            SmoothReveal.CrossSwap(
                empty ? ChatScroll : EmptyState,
                empty ? EmptyState : ChatScroll,
                durationMs: 200,
                offsetY: 8.0);
        }
        else
        {
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ChatScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!IsVisible || !IsLoaded)
            {
                SmoothReveal.SnapVisible(EmptyState);
                SmoothReveal.SnapVisible(ChatScroll);
            }
        }

        if (!feedChanged && ChatFeedPanel.Children.Count > 0 && IsVisible && IsLoaded)
        {
            return;
        }

        ChatFeedPanel.Children.Clear();

        if (!empty)
        {
            foreach (var msg in messages.TakeLast(MaxRenderedMessages))
            {
                ChatFeedPanel.Children.Add(BuildMessageRow(msg));
            }
            ChatScroll.ScrollToBottom();
            if (IsVisible && IsLoaded)
            {
                AnimateVisibleTailRows();
            }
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
        if (_wasEmpty)
        {
            _wasEmpty = false;
            if (IsVisible && IsLoaded)
            {
                SmoothReveal.CrossSwap(EmptyState, ChatScroll, durationMs: 185, offsetY: 6.0);
            }
            else
            {
                EmptyState.Visibility = Visibility.Collapsed;
                ChatScroll.Visibility = Visibility.Visible;
            }
        }

        var row = BuildMessageRow(message);
        ChatFeedPanel.Children.Add(row);
        while (ChatFeedPanel.Children.Count > MaxRenderedMessages)
        {
            ChatFeedPanel.Children.RemoveAt(0);
        }
        _lastFeedSignature = $"{ChatFeedPanel.Children.Count}:{message.Author}:{message.Text}";
        ChatScroll.ScrollToBottom();

        if (IsVisible && IsLoaded)
        {
            SmoothReveal.Reveal(row, delayMs: 0, durationMs: 195, offsetY: 8.0, startScale: 0.97);
        }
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
