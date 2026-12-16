using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class CallPanelView : UserControl
{
    private bool? _lastMicMuted;

    public event EventHandler? MicToggleClicked;
    public event EventHandler? TestSpeakerClicked;
    public event EventHandler? TestMicClicked;
    public event EventHandler? CheckCameraClicked;
    public event EventHandler? DiscordConnectClicked;
    public event EventHandler? DiscordMuteClicked;
    public event EventHandler? DiscordDeafenClicked;
    public event EventHandler? DiscordPttClicked;
    public event EventHandler? DiscordKrispClicked;
    public event EventHandler<float>? DiscordOutputVolumeDelta;
    public event EventHandler? DiscordLeaveClicked;

    public CallPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var targets = CollectEntranceTargets();
        if (e.NewValue is true)
        {
            SmoothReveal.StaggerElements(targets, stepMs: 22, maxTotalStaggerMs: 110, durationMs: 215, offsetY: 9.0, startScale: 0.96);
        }
        else
        {
            foreach (var target in targets)
            {
                SmoothReveal.SnapVisible(target);
            }
        }
    }

    private List<UIElement> CollectEntranceTargets()
    {
        var targets = new List<UIElement>(8);
        if (Content is Grid root)
        {
            if (root.Children.Count > 0) targets.Add(root.Children[0]); // Mic circle column
            if (root.Children.Count > 1 && root.Children[1] is StackPanel rightCol)
            {
                foreach (UIElement child in rightCol.Children)
                {
                    targets.Add(child);
                }
            }
        }
        return targets;
    }

    public void ApplySnapshot(SystemControlSnapshot c, LocalizationService loc)
    {
        CallsTitleText.Text = loc.T("Ready for calls");
        CallsSubText.Text = loc.T("Test your mic and speaker before you join.");
        CallsMicHint.Text = loc.T("Click to mute");
        CheckCameraText.Text = loc.T("Check camera");
        CallsMicLabel.Text = c.IsMicMuted ? loc.T("Microphone muted") : loc.T("Mic on");

        if (_lastMicMuted.HasValue && _lastMicMuted.Value != c.IsMicMuted && IsVisible && IsLoaded)
        {
            SmoothReveal.FadeIn(CallsMicLabel, 0, 165, fromOpacity: 0.25);
        }
        _lastMicMuted = c.IsMicMuted;

        var danger = (Brush)System.Windows.Application.Current.FindResource("TileDangerBrush");
        var normal = (Brush)System.Windows.Application.Current.FindResource("MicCircleBgBrush");
        CallsMicCircleBtn.Background = c.IsMicMuted ? danger : normal;
        CallsMicIcon.Data = (Geometry)System.Windows.Application.Current.FindResource(c.IsMicMuted ? "Lucide_MicOff" : "Lucide_Mic");

        if (CallsOutputCombo.Items.Count == 0)
        {
            foreach (var d in c.OutputDevices) CallsOutputCombo.Items.Add(d.Name);
            if (CallsOutputCombo.Items.Count == 0)
            {
                CallsOutputCombo.Items.Add(loc.T("No audio outputs detected"));
                CallsOutputCombo.IsEnabled = false;
                TestSpeakerBtn.IsEnabled = false;
            }
            else
            {
                CallsOutputCombo.IsEnabled = true;
                TestSpeakerBtn.IsEnabled = true;
            }
            CallsOutputCombo.SelectedIndex = 0;
        }
        if (CallsInputCombo.Items.Count == 0)
        {
            foreach (var d in c.InputDevices) CallsInputCombo.Items.Add(d.Name);
            if (CallsInputCombo.Items.Count == 0)
            {
                CallsInputCombo.Items.Add(loc.T("No microphones detected"));
                CallsInputCombo.IsEnabled = false;
                TestMicBtn.IsEnabled = false;
            }
            else
            {
                CallsInputCombo.IsEnabled = true;
                TestMicBtn.IsEnabled = true;
            }
            CallsInputCombo.SelectedIndex = 0;
        }
    }

    public void ApplyDiscordSnapshot(DiscordStateSnapshot discord, LocalizationService loc)
    {
        DiscordConnectBtnText.Text = discord.Connected ? loc.T("Connected") : loc.T("Discord");
        bool inVoice = discord.Connected && discord.InVoice;
        IdleCallSection.Visibility = inVoice ? Visibility.Collapsed : Visibility.Visible;
        DiscordVoiceSection.Visibility = inVoice ? Visibility.Visible : Visibility.Collapsed;
        if (!inVoice) return;

        DiscordChannelText.Text = string.IsNullOrWhiteSpace(discord.ChannelName) ? loc.T("Voice Channel") : discord.ChannelName;
        DiscordGuildText.Text = string.IsNullOrWhiteSpace(discord.GuildName) ? "Discord Voice" : discord.GuildName;
        if (discord.CallStartedUtc is DateTimeOffset joined)
        {
            var elapsed = DateTimeOffset.UtcNow - joined;
            DiscordTimerText.Text = elapsed.TotalHours >= 1
                ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}"
                : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        }
        else
        {
            DiscordTimerText.Text = "00:00";
        }

        DiscordMuteBtn.Content = discord.SelfMute ? loc.T("Unmute") : loc.T("Mute");
        DiscordMuteBtn.Style = (Style)System.Windows.Application.Current.FindResource(discord.SelfMute ? "WhitePillBtnStyle" : "PillBtnStyle");
        DiscordDeafenBtn.Content = discord.SelfDeaf ? loc.T("Undeafen") : loc.T("Deafen");
        DiscordDeafenBtn.Style = (Style)System.Windows.Application.Current.FindResource(discord.SelfDeaf ? "WhitePillBtnStyle" : "PillBtnStyle");
        DiscordPttBtn.Content = discord.PushToTalk ? "PTT" : "VAD";
        DiscordKrispBtn.Content = discord.NoiseSuppression ? "Krisp On" : "Krisp Off";
        DiscordKrispBtn.Style = (Style)System.Windows.Application.Current.FindResource(discord.NoiseSuppression ? "WhitePillBtnStyle" : "PillBtnStyle");
        DiscordVolLabel.Text = $"{(int)Math.Round(discord.OutputVolume)}%";
        DiscordLeaveText.Text = loc.T("Leave");

        var primaryBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var mutedBrush = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var accentBrush = (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");
        var cardBg = (Brush)System.Windows.Application.Current.FindResource("TileSurfaceBrush");

        var pills = new List<UIElement>(Math.Min(discord.Members.Count, 8));
        foreach (var member in discord.Members.Take(8))
        {
            bool speaking = member.IsSpeaking;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = cardBg,
                BorderBrush = speaking ? accentBrush : System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 5, 4)
            };
            chip.Child = new TextBlock
            {
                Text = member.SelfMute || member.SelfDeaf || member.LocalMute ? $"{member.Name} (M)" : member.Name,
                Foreground = speaking ? primaryBrush : mutedBrush,
                FontSize = 11,
                FontWeight = speaking ? FontWeights.SemiBold : FontWeights.Normal
            };
            pills.Add(chip);
        }
        DiscordSpeakersList.ItemsSource = pills;
    }

    private void MicBtn_Click(object sender, RoutedEventArgs e) => MicToggleClicked?.Invoke(this, EventArgs.Empty);
    private void TestSpeakerBtn_Click(object sender, RoutedEventArgs e) => TestSpeakerClicked?.Invoke(this, EventArgs.Empty);
    private void TestMicBtn_Click(object sender, RoutedEventArgs e) => TestMicClicked?.Invoke(this, EventArgs.Empty);
    private void CheckCameraBtn_Click(object sender, RoutedEventArgs e) => CheckCameraClicked?.Invoke(this, EventArgs.Empty);
    private void DiscordConnectBtn_Click(object sender, RoutedEventArgs e) => DiscordConnectClicked?.Invoke(this, EventArgs.Empty);
    private void DiscordMuteBtn_Click(object sender, RoutedEventArgs e) => DiscordMuteClicked?.Invoke(this, EventArgs.Empty);
    private void DiscordDeafenBtn_Click(object sender, RoutedEventArgs e) => DiscordDeafenClicked?.Invoke(this, EventArgs.Empty);
    private void DiscordPttBtn_Click(object sender, RoutedEventArgs e) => DiscordPttClicked?.Invoke(this, EventArgs.Empty);
    private void DiscordKrispBtn_Click(object sender, RoutedEventArgs e) => DiscordKrispClicked?.Invoke(this, EventArgs.Empty);
    private void DiscordVolDownBtn_Click(object sender, RoutedEventArgs e) => DiscordOutputVolumeDelta?.Invoke(this, -10f);
    private void DiscordVolUpBtn_Click(object sender, RoutedEventArgs e) => DiscordOutputVolumeDelta?.Invoke(this, 10f);
    private void DiscordLeaveBtn_Click(object sender, RoutedEventArgs e) => DiscordLeaveClicked?.Invoke(this, EventArgs.Empty);
}
