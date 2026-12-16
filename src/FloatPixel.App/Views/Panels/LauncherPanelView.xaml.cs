using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Settings;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class LauncherPanelView : UserControl
{
    private string _lastSlotsSignature = string.Empty;

    public event EventHandler? ScreenshotClicked;
    public event EventHandler? SnipClicked;
    public event EventHandler? RecordClicked;
    public event EventHandler? CleanRamClicked;

    public LauncherPanelView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (Content is not Grid root) return;
        var quickRow = root.Children.Count > 0 ? root.Children[0] : null;

        if (e.NewValue is true)
        {
            if (quickRow is not null)
            {
                SmoothReveal.Reveal(quickRow, delayMs: 0, durationMs: 205, offsetY: 8.0, startScale: 0.98);
            }
            if (AppLaunchSlotsGrid.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(
                    AppLaunchSlotsGrid,
                    stepMs: 20,
                    maxTotalStaggerMs: 110,
                    durationMs: 215,
                    offsetY: 10.0,
                    startScale: 0.95);
            }
        }
        else
        {
            SmoothReveal.SnapVisible(quickRow);
            SmoothReveal.SnapChildren(AppLaunchSlotsGrid);
        }
    }

    public void BindSlots(NotchSettings settings, LocalizationService loc, Action onSave)
    {
        ScreenshotText.Text = loc.T("Screenshot");
        SnipText.Text = loc.T("Snip");
        RecordText.Text = loc.T("Record");

        string sig = string.Join("|", Enumerable.Range(0, 6).Select(i => i < settings.LaunchApps.Count ? settings.LaunchApps[i] : string.Empty));
        bool changed = !string.Equals(sig, _lastSlotsSignature, StringComparison.Ordinal);
        if (!changed && AppLaunchSlotsGrid.Children.Count == 6 && IsVisible && IsLoaded)
        {
            return;
        }
        _lastSlotsSignature = sig;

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
            System.Windows.Controls.Button btn;

            if (hasApp)
            {
                string label = Path.GetFileNameWithoutExtension(path!);
                var (iconImg, domColor) = ShortcutVisualHelper.ExtractExecutableVisual(path!);
                string? seedHex = domColor is System.Windows.Media.Color dc ? $"#{dc.R:X2}{dc.G:X2}{dc.B:X2}" : null;
                var palette = ShortcutVisualHelper.ResolveBrandStyle(label, path!, seedHex);

                var slotHost = new Grid { Width = 64, Height = 64, ClipToBounds = false };
                var glowHalo = new Border
                {
                    Margin = new Thickness(-6),
                    CornerRadius = new CornerRadius(15),
                    Background = ShortcutVisualHelper.CreateHoverGlowBrush(palette.Glow),
                    Opacity = 0.0,
                    IsHitTestVisible = false
                };
                slotHost.Children.Add(glowHalo);

                var slotScale = new ScaleTransform(1.0, 1.0);
                var slotBorder = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Background = ShortcutVisualHelper.CreateOpaqueGradient(palette.Start, palette.Mid, palette.End),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                    BorderThickness = new Thickness(1),
                    ClipToBounds = true,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                    RenderTransform = slotScale
                };

                var innerGrid = new Grid();
                var sheen = new Border
                {
                    IsHitTestVisible = false,
                    Opacity = 0.0,
                    Background = new LinearGradientBrush(
                        System.Windows.Media.Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF),
                        System.Windows.Media.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF),
                        new System.Windows.Point(0, 0),
                        new System.Windows.Point(1, 0.9))
                };
                innerGrid.Children.Add(sheen);

                if (iconImg is not null)
                {
                    var img = new System.Windows.Controls.Image
                    {
                        Source = iconImg,
                        Width = 32,
                        Height = 32,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    innerGrid.Children.Add(img);
                }
                else
                {
                    innerGrid.Children.Add(new TextBlock
                    {
                        Text = label[..Math.Min(2, label.Length)].ToUpperInvariant(),
                        Foreground = white,
                        FontSize = 18,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                btn = new System.Windows.Controls.Button
                {
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    FocusVisualStyle = null,
                    Content = innerGrid
                };
                var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
                tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
                btn.Template = tpl;
                slotBorder.Child = btn;
                slotHost.Children.Add(slotBorder);
                ShortcutVisualHelper.AttachHoverGlow(btn, glowHalo, sheen, slotScale, slotBorder);
                System.Windows.Automation.AutomationProperties.SetName(btn, label);
                sp.Children.Add(slotHost);
            }
            else
            {
                btn = new System.Windows.Controls.Button
                {
                    Width = 64,
                    Height = 64,
                    Style = (Style)System.Windows.Application.Current.FindResource("TileBtnStyle"),
                    HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
                    Background = dropBg,
                    BorderBrush = divider,
                    BorderThickness = new Thickness(1),
                    Foreground = subtle,
                    Content = new System.Windows.Shapes.Path
                    {
                        Width = 18,
                        Height = 18,
                        Stretch = Stretch.Uniform,
                        Stroke = subtle,
                        StrokeThickness = 1.8,
                        Data = plusGeo
                    }
                };
                System.Windows.Automation.AutomationProperties.SetName(btn, loc.T("Add"));
                sp.Children.Add(btn);
            }

            btn.Click += (_, _) =>
            {
                if (hasApp)
                {
                    try { Process.Start(new ProcessStartInfo(path!) { UseShellExecute = true }); } catch { }
                }
                else
                {
                    BrowseForSlot(idx, settings, loc, onSave);
                }
            };

            btn.AllowDrop = true;
            btn.Drop += (_, e) =>
            {
                if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
                {
                    while (settings.LaunchApps.Count <= idx) settings.LaunchApps.Add(string.Empty);
                    settings.LaunchApps[idx] = files[0];
                    onSave();
                    BindSlots(settings, loc, onSave);
                }
            };

            var menu = new System.Windows.Controls.ContextMenu();
            var pickItem = new System.Windows.Controls.MenuItem { Header = loc.T("Choose…") };
            pickItem.Click += (_, _) => BrowseForSlot(idx, settings, loc, onSave);
            menu.Items.Add(pickItem);

            if (hasApp)
            {
                var clearItem = new System.Windows.Controls.MenuItem { Header = loc.T("Remove") };
                clearItem.Click += (_, _) =>
                {
                    if (idx < settings.LaunchApps.Count)
                    {
                        settings.LaunchApps[idx] = string.Empty;
                        onSave();
                        BindSlots(settings, loc, onSave);
                    }
                };
                menu.Items.Add(clearItem);
            }
            btn.ContextMenu = menu;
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

        if (IsVisible && IsLoaded && changed)
        {
            SmoothReveal.StaggerChildren(
                AppLaunchSlotsGrid,
                stepMs: 20,
                maxTotalStaggerMs: 110,
                durationMs: 215,
                offsetY: 10.0,
                startScale: 0.95);
        }
    }

    private void BrowseForSlot(int idx, NotchSettings settings, LocalizationService loc, Action onSave)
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

    private void ScreenshotBtn_Click(object sender, RoutedEventArgs e) => ScreenshotClicked?.Invoke(this, EventArgs.Empty);
    private void SnipBtn_Click(object sender, RoutedEventArgs e) => SnipClicked?.Invoke(this, EventArgs.Empty);
    private void RecordBtn_Click(object sender, RoutedEventArgs e) => RecordClicked?.Invoke(this, EventArgs.Empty);
    private void CleanRamBtn_Click(object sender, RoutedEventArgs e) => CleanRamClicked?.Invoke(this, EventArgs.Empty);

    public void UpdateRecordingState(bool isRecording, TimeSpan elapsed, LocalizationService loc)
    {
        if (isRecording)
        {
            RecordBtn.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x36, 0xEF, 0x44, 0x44));
            RecordBtn.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x78, 0xEF, 0x44, 0x44));
            RecordBtn.BorderThickness = new Thickness(1);
            RecordText.Text = $"{loc.T("Stop")} {(int)elapsed.TotalMinutes:D2}:{elapsed.Seconds:D2}";
        }
        else
        {
            RecordBtn.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
            RecordBtn.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
            RecordBtn.ClearValue(System.Windows.Controls.Control.BorderThicknessProperty);
            RecordText.Text = loc.T("Record");
        }
    }
}
