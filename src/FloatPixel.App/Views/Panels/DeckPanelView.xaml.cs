using System.Windows;
using System.Windows.Controls;
using FloatPixel.Core.Localization;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class DeckPanelView : UserControl
{
    public event EventHandler? ToggleClicked;
    public event EventHandler? GetAppClicked;

    public DeckPanelView()
    {
        InitializeComponent();
    }

    public void UpdateState(bool isRunning, string? endpointUrl, int port, bool bindFailed, LocalizationService loc)
    {
        DeckTitleText.Text = loc.T("Your phone, as a deck for this PC");
        DeckSub1Text.Text = loc.T("A trackpad, music, apps, and modes for games and slides.");
        DeckSub2Text.Text = loc.T("With the free Float Pixel Deck app on your phone.");
        DeckGetAppText.Text = loc.T("Get the app");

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
    }

    private void DeckToggleBtn_Click(object sender, RoutedEventArgs e) => ToggleClicked?.Invoke(this, EventArgs.Empty);
    private void DeckGetAppBtn_Click(object sender, RoutedEventArgs e) => GetAppClicked?.Invoke(this, EventArgs.Empty);
}
