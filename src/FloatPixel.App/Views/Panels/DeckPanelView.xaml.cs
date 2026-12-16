using System.Windows;
using System.Windows.Controls;
using FloatPixel.Core.Localization;
using FloatPixel.Helpers;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class DeckPanelView : UserControl
{
    private bool? _lastIsRunning;
    private bool _lastBindFailed;

    public event EventHandler? ToggleClicked;
    public event EventHandler? GetAppClicked;

    public DeckPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (Content is not System.Windows.Controls.Panel root) return;
        if (e.NewValue is true)
        {
            SmoothReveal.StaggerChildren(root, stepMs: 22, maxTotalStaggerMs: 95, durationMs: 215, offsetY: 8.0, startScale: 0.98);
        }
        else
        {
            SmoothReveal.SnapChildren(root);
        }
    }

    public void UpdateState(bool isRunning, string? endpointUrl, int port, bool bindFailed, LocalizationService loc)
    {
        DeckTitleText.Text = loc.T("Your phone, as a deck for this PC");
        DeckSub1Text.Text = loc.T("A trackpad, music, apps, and modes for games and slides.");
        DeckSub2Text.Text = loc.T("With the free Float Pixel Deck app on your phone.");
        DeckGetAppText.Text = loc.T("Get the app");

        bool statusChanged = _lastIsRunning.HasValue && (_lastIsRunning.Value != isRunning || _lastBindFailed != bindFailed);
        _lastIsRunning = isRunning;
        _lastBindFailed = bindFailed;

        if (isRunning)
        {
            DeckToggleText.Text = loc.T("Turn off");
            DeckStatusText.Text = $"{loc.T("PC Deck is on")} — {endpointUrl}";
        }
        else if (bindFailed)
        {
            DeckToggleText.Text = loc.T("Turn on");
            DeckStatusText.Text = $"{loc.T("PC Deck could not start")} (:{port})";
        }
        else
        {
            DeckToggleText.Text = loc.T("Turn on");
            DeckStatusText.Text = loc.T("Off until you turn it on. Allow each phone here.");
        }

        if (statusChanged && IsVisible && IsLoaded)
        {
            SmoothReveal.Reveal(DeckStatusText, 0, 185, offsetY: 4.0, startScale: 1.0);
        }
    }

    private void DeckToggleBtn_Click(object sender, RoutedEventArgs e) => ToggleClicked?.Invoke(this, EventArgs.Empty);
    private void DeckGetAppBtn_Click(object sender, RoutedEventArgs e) => GetAppClicked?.Invoke(this, EventArgs.Empty);
}
