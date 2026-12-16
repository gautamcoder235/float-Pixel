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
            if (CallsOutputCombo.Items.Count > 0) CallsOutputCombo.SelectedIndex = 0;
        }
        if (CallsInputCombo.Items.Count == 0)
        {
            foreach (var d in c.InputDevices) CallsInputCombo.Items.Add(d.Name);
            if (CallsInputCombo.Items.Count > 0) CallsInputCombo.SelectedIndex = 0;
        }
    }

    private void MicBtn_Click(object sender, RoutedEventArgs e) => MicToggleClicked?.Invoke(this, EventArgs.Empty);
    private void TestSpeakerBtn_Click(object sender, RoutedEventArgs e) => TestSpeakerClicked?.Invoke(this, EventArgs.Empty);
    private void TestMicBtn_Click(object sender, RoutedEventArgs e) => TestMicClicked?.Invoke(this, EventArgs.Empty);
    private void CheckCameraBtn_Click(object sender, RoutedEventArgs e) => CheckCameraClicked?.Invoke(this, EventArgs.Empty);
}
