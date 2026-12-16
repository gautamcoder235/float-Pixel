using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Settings;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class LauncherPanelView : UserControl
{
    public event EventHandler? ScreenshotClicked;
    public event EventHandler? SnipClicked;
    public event EventHandler? RecordClicked;
    public event EventHandler? CleanRamClicked;

    public LauncherPanelView()
    {
        InitializeComponent();
    }

    public void BindSlots(NotchSettings settings, LocalizationService loc, Action onSave)
    {
        ScreenshotText.Text = loc.T("Screenshot");
        SnipText.Text = loc.T("Snip");
        RecordText.Text = loc.T("Record");

        AppLaunchSlotsGrid.Children.Clear();
        var plusGeo = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Plus");
        var tileBg = (Brush)System.Windows.Application.Current.FindResource("TileSurfaceBrush");
        var dropBg = (Brush)System.Windows.Application.Current.FindResource("DropzoneBgBrush");
        var divider = (Brush)System.Windows.Application.Current.FindResource("DividerBrush");
        var white = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var subtle = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");

        for (int i = 0; i < 6; i++)
        {
            int idx = i;
            string? path = idx < settings.LaunchApps.Count ? settings.LaunchApps[idx] : null;
            bool hasApp = !string.IsNullOrWhiteSpace(path) && File.Exists(path);

            var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(4) };
            var btn = new System.Windows.Controls.Button
            {
                Width = 64,
                Height = 64,
                Style = (Style)System.Windows.Application.Current.FindResource("TileBtnStyle"),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
                Background = hasApp ? tileBg : dropBg,
                BorderBrush = divider,
                BorderThickness = new Thickness(hasApp ? 0 : 1),
                Foreground = hasApp ? white : subtle
            };

            if (hasApp)
            {
                string label = Path.GetFileNameWithoutExtension(path!);
                btn.Content = new TextBlock
                {
                    Text = label[..Math.Min(2, label.Length)].ToUpperInvariant(),
                    FontSize = 18,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center
                };
            }
            else
            {
                btn.Content = new System.Windows.Shapes.Path
                {
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform,
                    Stroke = subtle,
                    StrokeThickness = 1.8,
                    Data = plusGeo
                };
            }

            btn.Click += (_, _) =>
            {
                if (hasApp)
                {
                    try { Process.Start(new ProcessStartInfo(path!) { UseShellExecute = true }); } catch { }
                }
                else
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Executables (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*" };
                    if (dlg.ShowDialog() == true)
                    {
                        while (settings.LaunchApps.Count <= idx) settings.LaunchApps.Add(string.Empty);
                        settings.LaunchApps[idx] = dlg.FileName;
                        onSave();
                        BindSlots(settings, loc, onSave);
                    }
                }
            };

            sp.Children.Add(btn);
            sp.Children.Add(new TextBlock
            {
                Text = hasApp ? Path.GetFileNameWithoutExtension(path!) : loc.T("Add"),
                Foreground = subtle,
                FontSize = 11,
                MaxWidth = 68,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            });
            AppLaunchSlotsGrid.Children.Add(sp);
        }
    }

    private void ScreenshotBtn_Click(object sender, RoutedEventArgs e) => ScreenshotClicked?.Invoke(this, EventArgs.Empty);
    private void SnipBtn_Click(object sender, RoutedEventArgs e) => SnipClicked?.Invoke(this, EventArgs.Empty);
    private void RecordBtn_Click(object sender, RoutedEventArgs e) => RecordClicked?.Invoke(this, EventArgs.Empty);
    private void CleanRamBtn_Click(object sender, RoutedEventArgs e) => CleanRamClicked?.Invoke(this, EventArgs.Empty);
}
