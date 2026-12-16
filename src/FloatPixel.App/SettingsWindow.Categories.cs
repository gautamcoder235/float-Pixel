using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FloatPixel.Core.Entitlement;
using FloatPixel.Core.Services;
using FloatPixel.Core.Settings;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using MouseButtonState = System.Windows.Input.MouseButtonState;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace FloatPixel;

public partial class SettingsWindow
{
    private const string DefaultDayClockStyle = "Classic";
    private const string DiscordRedirectUri = "http://127.0.0.1";
    private const string DiscordDeveloperPortalUrl = "https://discord.com/developers/applications";
    private const int ColorWheelSize = 148;
    private const double ColorWheelRadius = 72.0;

    private static BitmapSource? s_hsvWheelBitmap;

    private void RenderWidgets()
    {
        AddSectionHeader(_loc.T("Day clock").ToUpperInvariant());
        AddToggleRow(
            _loc.T("Day clock on the desktop"),
            _loc.T("The day, date and time in big spaced letters on your wallpaper, with nothing behind them. Drag it to move it; scroll on it or right-click it to resize it and change its colour."),
            GetExtraBool("DesktopClockEnabled", false),
            v =>
            {
                SetExtraBool("DesktopClockEnabled", v);
                SaveAndNotify();
            });

        AddDayClockStyleRow();
        AddDayClockColorWheelRow();

        AddSectionHeader(_loc.T("Widgets").ToUpperInvariant());
        AddSegmentedRow(_loc.T("Widget size"), _loc.T("Relative size and proportion ratio of widget cards."), ["Compact", "Balanced", "Large"], _settings.WidgetSize, v => { _settings.WidgetSize = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Date"), _loc.T("Show the 7-day calendar strip."), _settings.ShowDateWidget, v => { _settings.ShowDateWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Focus timer"), _loc.T("A Pomodoro timer you start on the island"), _settings.ShowTimerWidget, v => { _settings.ShowTimerWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Weather"), _loc.T("Live local weather via Open-Meteo."), _settings.ShowWeatherWidget, v => { _settings.ShowWeatherWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Stats"), _loc.T("Live CPU, GPU, RAM, and network sparklines."), _settings.ShowStatsWidget, v => { _settings.ShowStatsWidget = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Fahrenheit"), _loc.T("Show temperatures in °F instead of °C."), _settings.WeatherFahrenheit, v => { _settings.WeatherFahrenheit = v; SaveAndNotify(); });

        AddDateTimeSettingsSection();

        AddSliderRow(_loc.T("Focus minutes"), _loc.T("Pomodoro focus length."), 5, 90, _settings.FocusMinutes, v => { _settings.FocusMinutes = v; SaveAndNotify(); });
        AddSliderRow(_loc.T("Break minutes"), _loc.T("Pomodoro break length."), 1, 30, _settings.BreakMinutes, v => { _settings.BreakMinutes = v; SaveAndNotify(); });
        AddTextInputRow(_loc.T("Note"), _loc.T("Quick note displayed on the Widgets card."), _settings.NoteText, _loc.T("Done"), val =>
        {
            _settings.NoteText = val;
            SaveAndNotify();
        });
    }

    private void AddDayClockStyleRow()
    {
        var grid = CreateSettingRowGrid(
            _loc.T("Style"),
            _loc.T("Classic spaces the weekday out in big capitals. Big date shows the day's number large with the rest beside it; Stacked words puts the weekday, date and time in three lines; Outline draws the classic in outlined letters; Mono time shows the time in large even digits with the day under it."));

        string currentStyle = GetExtraString("DesktopClockStyle", DefaultDayClockStyle);
        string[] styleOptions = ["Classic", "Big date", "Stacked words", "Outline", "Mono time"];

        var shell = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x0F, 0x13)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4),
            MaxWidth = 284,
            VerticalAlignment = VerticalAlignment.Center
        };

        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal
        };

        var pillStyle = (Style)Application.Current.FindResource("PillBtnStyle");
        var whitePillStyle = (Style)Application.Current.FindResource("WhitePillBtnStyle");
        var activeBg = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF5));
        activeBg.Freeze();

        void RebuildPills()
        {
            wrap.Children.Clear();
            foreach (var opt in styleOptions)
            {
                bool active = string.Equals(opt, currentStyle, StringComparison.OrdinalIgnoreCase);
                var btn = new Button
                {
                    Content = _loc.T(opt),
                    Style = active ? whitePillStyle : pillStyle,
                    Background = active ? activeBg : Brushes.Transparent,
                    Foreground = active ? ResBrush("TextInverseBrush") : ResBrush("TextMutedBrush"),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(11, 5, 11, 5),
                    FontSize = 12,
                    Margin = new Thickness(2)
                };

                var captured = opt;
                btn.Click += (_, _) =>
                {
                    if (_isLoading) return;
                    currentStyle = captured;
                    SetExtraString("DesktopClockStyle", captured);
                    SaveAndNotify();
                    RebuildPills();
                };
                wrap.Children.Add(btn);
            }
        }

        RebuildPills();
        shell.Child = wrap;
        Grid.SetColumn(shell, 1);
        grid.Children.Add(shell);
        AddSettingRow(grid);
    }

    private void AddDayClockColorWheelRow()
    {
        var grid = CreateSettingRowGrid(
            _loc.T("Colour"),
            _loc.T("Pick anywhere on the wheel. The middle is white; the bar under it goes from black to full brightness."));

        var initialColor = TryParseHexColor(_settings.DesktopClockColorHex, out var parsed)
            ? parsed
            : Colors.White;
        var (hue, sat, val) = ColorToHsv(initialColor);

        var container = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 148x148 Circular HSV Color Wheel
        var wheelCanvas = new Canvas
        {
            Width = ColorWheelSize,
            Height = ColorWheelSize,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand
        };

        var wheelImage = new Image
        {
            Width = ColorWheelSize,
            Height = ColorWheelSize,
            Source = GetOrCreateHsvWheelBitmap(),
            IsHitTestVisible = false
        };
        wheelCanvas.Children.Add(wheelImage);

        var dimMask = new Ellipse
        {
            Width = ColorWheelRadius * 2.0,
            Height = ColorWheelRadius * 2.0,
            Fill = Brushes.Black,
            Opacity = (1.0 - val) * 0.88,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(dimMask, (ColorWheelSize - ColorWheelRadius * 2.0) * 0.5);
        Canvas.SetTop(dimMask, (ColorWheelSize - ColorWheelRadius * 2.0) * 0.5);
        wheelCanvas.Children.Add(dimMask);

        var wheelRim = new Ellipse
        {
            Width = ColorWheelRadius * 2.0,
            Height = ColorWheelRadius * 2.0,
            Stroke = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(wheelRim, (ColorWheelSize - ColorWheelRadius * 2.0) * 0.5);
        Canvas.SetTop(wheelRim, (ColorWheelSize - ColorWheelRadius * 2.0) * 0.5);
        wheelCanvas.Children.Add(wheelRim);

        var reticleOuter = new Ellipse
        {
            Width = 16,
            Height = 16,
            Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0x00, 0x00, 0x00)),
            StrokeThickness = 1.5,
            IsHitTestVisible = false
        };
        var reticleDot = new Ellipse
        {
            Width = 14,
            Height = 14,
            Stroke = Brushes.White,
            StrokeThickness = 2,
            Fill = new SolidColorBrush(initialColor),
            IsHitTestVisible = false
        };
        wheelCanvas.Children.Add(reticleOuter);
        wheelCanvas.Children.Add(reticleDot);

        // Horizontal brightness bar (148x10)
        var barCanvas = new Canvas
        {
            Width = ColorWheelSize,
            Height = 16,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var brightStart = new GradientStop(Colors.Black, 0.0);
        var brightEnd = new GradientStop(HsvToColor(hue, sat, 1.0), 1.0);
        var brightBrush = new LinearGradientBrush(new GradientStopCollection { brightStart, brightEnd }, new Point(0, 0.5), new Point(1, 0.5));

        var barTrack = new Border
        {
            Width = ColorWheelSize,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Background = brightBrush,
            IsHitTestVisible = false
        };
        Canvas.SetTop(barTrack, 3);
        barCanvas.Children.Add(barTrack);

        var barThumb = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = Brushes.White,
            Stroke = new SolidColorBrush(Color.FromArgb(0xA0, 0x00, 0x00, 0x00)),
            StrokeThickness = 1.5,
            IsHitTestVisible = false
        };
        Canvas.SetTop(barThumb, 2);
        barCanvas.Children.Add(barThumb);

        var hexText = new TextBlock
        {
            Text = FormatHex(initialColor),
            FontFamily = (FontFamily)Application.Current.FindResource("ActiveMonoFont"),
            FontSize = 12,
            Foreground = ResBrush("TextSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0)
        };

        void SyncColorUi(bool persist)
        {
            var color = HsvToColor(hue, sat, val);
            string hex = FormatHex(color);

            double center = ColorWheelSize * 0.5;
            double rad = hue * (Math.PI / 180.0);
            double dist = sat * ColorWheelRadius;
            double rx = center + Math.Cos(rad) * dist;
            double ry = center + Math.Sin(rad) * dist;

            Canvas.SetLeft(reticleOuter, rx - 8.0);
            Canvas.SetTop(reticleOuter, ry - 8.0);
            Canvas.SetLeft(reticleDot, rx - 7.0);
            Canvas.SetTop(reticleDot, ry - 7.0);
            reticleDot.Fill = new SolidColorBrush(color);

            dimMask.Opacity = (1.0 - val) * 0.88;
            brightEnd.Color = HsvToColor(hue, sat, 1.0);
            Canvas.SetLeft(barThumb, val * (ColorWheelSize - barThumb.Width));

            hexText.Text = hex;

            if (persist && !_isLoading)
            {
                _settings.DesktopClockColorHex = hex;
                SaveAndNotify();
            }
        }

        void UpdateFromWheelPoint(Point pt, bool persist)
        {
            double center = ColorWheelSize * 0.5;
            double dx = pt.X - center;
            double dy = pt.Y - center;
            double dist = Math.Min(ColorWheelRadius, Math.Sqrt(dx * dx + dy * dy));
            sat = dist / ColorWheelRadius;
            if (dist > 0.5)
            {
                hue = (Math.Atan2(dy, dx) * (180.0 / Math.PI) + 360.0) % 360.0;
            }
            SyncColorUi(persist);
        }

        void UpdateFromBrightnessPoint(Point pt, bool persist)
        {
            val = Math.Clamp(pt.X / ColorWheelSize, 0.0, 1.0);
            SyncColorUi(persist);
        }

        wheelCanvas.MouseLeftButtonDown += (_, e) =>
        {
            wheelCanvas.CaptureMouse();
            UpdateFromWheelPoint(e.GetPosition(wheelCanvas), persist: true);
        };
        wheelCanvas.MouseMove += (_, e) =>
        {
            if (wheelCanvas.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            {
                UpdateFromWheelPoint(e.GetPosition(wheelCanvas), persist: true);
            }
        };
        wheelCanvas.MouseLeftButtonUp += (_, _) =>
        {
            if (wheelCanvas.IsMouseCaptured) wheelCanvas.ReleaseMouseCapture();
        };

        barCanvas.MouseLeftButtonDown += (_, e) =>
        {
            barCanvas.CaptureMouse();
            UpdateFromBrightnessPoint(e.GetPosition(barCanvas), persist: true);
        };
        barCanvas.MouseMove += (_, e) =>
        {
            if (barCanvas.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            {
                UpdateFromBrightnessPoint(e.GetPosition(barCanvas), persist: true);
            }
        };
        barCanvas.MouseLeftButtonUp += (_, _) =>
        {
            if (barCanvas.IsMouseCaptured) barCanvas.ReleaseMouseCapture();
        };

        SyncColorUi(persist: false);

        container.Children.Add(wheelCanvas);
        container.Children.Add(barCanvas);
        container.Children.Add(hexText);

        Grid.SetColumn(container, 1);
        grid.Children.Add(container);
        AddSettingRow(grid);
    }

    private void RenderWallpaper()
    {
        AddSectionHeader(_loc.T("Wallpaper").ToUpperInvariant());
        AddToggleRow(_loc.T("Live wallpaper"), _loc.T("Play a live wallpaper"), _settings.WallpaperEnabled, v => { _settings.WallpaperEnabled = v; SaveAndNotify(); });

        var pickerGrid = CreateSettingRowGrid(
            _loc.T("Video"),
            string.IsNullOrWhiteSpace(_settings.WallpaperPath)
                ? _loc.T("Choose a video for the live wallpaper")
                : _settings.WallpaperPath);

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var chooseBtn = new Button
        {
            Content = _loc.T("Choose a video…"),
            Style = (Style)Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(0, 0, 6, 0)
        };
        chooseBtn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = _loc.T("Choose a video for the live wallpaper"),
                Filter = "Video files|*.mp4;*.webm;*.mov;*.mkv;*.wmv;*.avi|All files|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                _settings.WallpaperPath = dlg.FileName;
                _settings.WallpaperEnabled = true;
                SaveAndNotify();
                RenderCategory(_activeCategory);
            }
        };
        btnBar.Children.Add(chooseBtn);

        if (!string.IsNullOrWhiteSpace(_settings.WallpaperPath))
        {
            var clearBtn = new Button
            {
                Content = _loc.T("Clear"),
                Style = (Style)Application.Current.FindResource("PillBtnStyle")
            };
            clearBtn.Click += (_, _) =>
            {
                _settings.WallpaperPath = string.Empty;
                _settings.WallpaperEnabled = false;
                SaveAndNotify();
                RenderCategory(_activeCategory);
            };
            btnBar.Children.Add(clearBtn);
        }

        Grid.SetColumn(btnBar, 1);
        pickerGrid.Children.Add(btnBar);
        AddSettingRow(pickerGrid);

        AddSliderRow(_loc.T("Volume"), _loc.T("Audio volume for the live wallpaper (0 = muted)."), 0, 100, _settings.WallpaperVolume, v => { _settings.WallpaperVolume = v; SaveAndNotify(); });
        AddSliderRow("Dim", _loc.T("Darkness overlay over the live wallpaper (%)."), 0, 90, _settings.WallpaperDim, v => { _settings.WallpaperDim = v; SaveAndNotify(); });
    }

    private void RenderCalls()
    {
        AddSectionHeader(_loc.T("Calls").ToUpperInvariant());
        AddToggleRow(_loc.T("Privacy indicator"), _loc.T("Show a live dot when your camera or microphone is active."), _settings.PrivacyIndicator, v => { _settings.PrivacyIndicator = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Call tab"), _loc.T("Test your mic and speaker before you join."), _settings.ShowCallActivity, v => { _settings.ShowCallActivity = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Check camera"), _loc.T("Enable quick camera verification in Calls."), _settings.CameraEnabled, v => { _settings.CameraEnabled = v; SaveAndNotify(); });

        AddSectionHeader("DISCORD CONNECT (OPENPIXEL IPC)");

        var snapshot = _onGetDiscordState?.Invoke();
        string statusLabel;
        string statusSubtitle;
        Brush pillBg;
        Brush pillBorder;
        Brush pillFg;

        if (snapshot is { InVoice: true })
        {
            statusLabel = "Connected · In Voice";
            statusSubtitle = !string.IsNullOrWhiteSpace(snapshot.ChannelName)
                ? $"{snapshot.GuildName} · #{snapshot.ChannelName}"
                : "Connected to Discord voice channel via local IPC.";
            pillBg = ResBrush("FreeBadgeBgBrush");
            pillBorder = ResBrush("FreeBadgeBorderBrush");
            pillFg = ResBrush("ClipboardImageAccentBrush");
        }
        else if (snapshot is { Connected: true })
        {
            statusLabel = "Connected";
            statusSubtitle = snapshot.Authenticated
                ? "Authenticated over local Discord Desktop IPC."
                : "Pipe connected; waiting for Discord authorization.";
            pillBg = ResBrush("FreeBadgeBgBrush");
            pillBorder = ResBrush("FreeBadgeBorderBrush");
            pillFg = ResBrush("ClipboardImageAccentBrush");
        }
        else if (snapshot is { Connecting: true })
        {
            statusLabel = "Connecting…";
            statusSubtitle = "Connecting to local Discord Desktop IPC (discord-ipc-0..9)…";
            pillBg = ResBrush("AgentBadgeBgBrush");
            pillBorder = ResBrush("AgentCardBorderBrush");
            pillFg = ResBrush("AgentBadgeFgBrush");
        }
        else
        {
            statusLabel = "Disconnected";
            statusSubtitle = "Connect a Discord Developer application to control mute, deafen, and voice members from the island.";
            pillBg = ResBrush("PillBgBrush");
            pillBorder = ResBrush("DividerBrush");
            pillFg = ResBrush("TextMutedBrush");
        }

        if (snapshot is not null && !string.IsNullOrWhiteSpace(snapshot.Error))
        {
            statusSubtitle = $"{snapshot.Error}";
        }

        var statusRow = CreateSettingRowGrid("Discord IPC Status", statusSubtitle);
        var statusPill = new Border
        {
            Background = pillBg,
            BorderBrush = pillBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = ResCornerRadius("RadiusPill"),
            Padding = new Thickness(12, 5, 12, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = statusLabel,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pillFg
            }
        };
        Grid.SetColumn(statusPill, 1);
        statusRow.Children.Add(statusPill);
        AddSettingRow(statusRow);

        TextBox? clientIdBox = null;
        TextBox? clientSecretBox = null;

        clientIdBox = AddTextInputRow(
            "Client ID",
            "Application ID from the Discord Developer Portal.",
            _settings.DiscordClientId,
            _loc.T("Done"),
            val =>
            {
                _settings.DiscordClientId = val.Trim();
                SaveAndNotify();
            },
            inputWidth: 190,
            liveUpdate: true,
            onLiveChange: val =>
            {
                _settings.DiscordClientId = val.Trim();
                SaveAndNotify();
            });

        clientSecretBox = AddTextInputRow(
            "Client Secret",
            "OAuth2 Client Secret from your Discord application.",
            _settings.DiscordClientSecret,
            _loc.T("Done"),
            val =>
            {
                _settings.DiscordClientSecret = val.Trim();
                SaveAndNotify();
            },
            inputWidth: 190,
            liveUpdate: true,
            onLiveChange: val =>
            {
                _settings.DiscordClientSecret = val.Trim();
                SaveAndNotify();
            });

        AddToggleRow(
            "Auto-connect at launch",
            "Automatically reconnect to Discord Desktop IPC when Float Pixel starts.",
            _settings.DiscordAutoConnect,
            v =>
            {
                _settings.DiscordAutoConnect = v;
                SaveAndNotify();
            });

        bool isSessionActive = snapshot is { Connected: true } or { Connecting: true };

        var actionStack = new StackPanel();
        actionStack.Children.Add(new TextBlock
        {
            Text = "Discord Connection",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = ResBrush("TextPrimaryBrush")
        });
        actionStack.Children.Add(new TextBlock
        {
            Text = $"Add {DiscordRedirectUri} under OAuth2 Redirects in the Discord Developer Portal, then connect.",
            FontSize = 12,
            Foreground = ResBrush("TextSubtitleBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 10)
        });

        var actionWrap = new WrapPanel { Orientation = Orientation.Horizontal };

        var connectBtn = new Button
        {
            Content = isSessionActive ? "Disconnect" : "Connect",
            Style = (Style)Application.Current.FindResource(isSessionActive ? "PillBtnStyle" : "WhitePillBtnStyle"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        connectBtn.Click += (_, _) =>
        {
            if (isSessionActive)
            {
                _onDisconnectDiscord?.Invoke();
            }
            else
            {
                if (clientIdBox is not null)
                {
                    _settings.DiscordClientId = (clientIdBox.Text ?? string.Empty).Trim();
                }
                if (clientSecretBox is not null)
                {
                    _settings.DiscordClientSecret = (clientSecretBox.Text ?? string.Empty).Trim();
                }
                SaveAndNotify();
                _onConnectDiscord?.Invoke();
            }
            RenderCategory(_activeCategory);
        };
        actionWrap.Children.Add(connectBtn);

        var portalBtn = new Button
        {
            Content = "Open Discord Developer Portal",
            Style = (Style)Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        portalBtn.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(DiscordDeveloperPortalUrl) { UseShellExecute = true });
            }
            catch
            {
                // Ignore shell launch errors if no default browser is registered.
            }
        };
        actionWrap.Children.Add(portalBtn);

        var copyBtn = new Button
        {
            Content = "Copy Redirect URL",
            Style = (Style)Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(0, 0, 0, 4)
        };
        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(DiscordRedirectUri);
                copyBtn.Content = "Copied!";
                var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
                resetTimer.Tick += (_, _) =>
                {
                    resetTimer.Stop();
                    copyBtn.Content = "Copy Redirect URL";
                };
                resetTimer.Start();
            }
            catch
            {
                // Clipboard can occasionally be locked by another process.
            }
        };
        actionWrap.Children.Add(copyBtn);

        actionStack.Children.Add(actionWrap);
        AddSettingRow(actionStack);
    }

    private void RenderStreaming()
    {
        AddSectionHeader(_loc.T("Streaming").ToUpperInvariant());
        AddToggleRow(_loc.T("Hide from screenshots and recordings"), _loc.T("You still see the island; screenshots, screen recordings, streams and screen sharing do not."), _settings.HideFromCaptures, v => { _settings.HideFromCaptures = v; SaveAndNotify(); });

        AddSectionHeader(_loc.T("OBS Studio").ToUpperInvariant());
        AddToggleRow(_loc.T("Connect to OBS"), _loc.T("In OBS, open Tools > WebSocket Server Settings and tick Enable WebSocket server. Nothing else is needed."), _settings.ObsEnabled, v => { _settings.ObsEnabled = v; SaveAndNotify(); });
        AddTextInputRow("OBS Port", _loc.T("Default OBS WebSocket v5 port is 4455."), _settings.ObsPort.ToString(), _loc.T("Done"), val =>
        {
            if (int.TryParse(val, out int port) && port is >= 1 and <= 65535)
            {
                _settings.ObsPort = port;
                SaveAndNotify();
            }
        }, inputWidth: 90);

        if (_onConnectObs is not null)
        {
            var obsRow = CreateSettingRowGrid(_loc.T("Connect OBS…"), _loc.T("Test the local OBS WebSocket v5 connection now."));
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var statusLbl = new TextBlock
            {
                Text = string.Empty,
                Foreground = ResBrush("TextMutedBrush"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                MaxWidth = 220,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var testBtn = new Button
            {
                Content = _loc.T("Connect OBS…"),
                Style = (Style)Application.Current.FindResource("PillBtnStyle")
            };
            testBtn.Click += async (_, _) =>
            {
                testBtn.IsEnabled = false;
                statusLbl.Text = _loc.T("OBS: waiting for OBS…");
                var msg = await _onConnectObs();
                statusLbl.Text = msg;
                testBtn.IsEnabled = true;
            };
            right.Children.Add(statusLbl);
            right.Children.Add(testBtn);
            Grid.SetColumn(right, 1);
            obsRow.Children.Add(right);
            AddSettingRow(obsRow);
        }

        AddSectionHeader(_loc.T("Chat").ToUpperInvariant());
        AddToggleRow(_loc.T("Chat"), _loc.T("Show the live stream chat tab on the island."), _settings.ChatEnabled, v => { _settings.ChatEnabled = v; SaveAndNotify(); });
        AddTextInputRow(_loc.T("Twitch channel"), _loc.T("Enter your Twitch channel name for anonymous read-only IRC chat."), _settings.TwitchChannel, _loc.T("Done"), val =>
        {
            _settings.TwitchChannel = val.Trim();
            SaveAndNotify();
        });
        AddTextInputRow(_loc.T("YouTube channel"), _loc.T("Optional YouTube handle or channel reference."), _settings.YouTubeChannel, _loc.T("Done"), val =>
        {
            _settings.YouTubeChannel = val.Trim();
            SaveAndNotify();
        });
        AddToggleRow(_loc.T("Lyrics"), _loc.T("Fetch synced and plain lyrics automatically via LRCLIB."), _settings.LyricsEnabled, v => { _settings.LyricsEnabled = v; SaveAndNotify(); });
        AddSliderRow("Deck companion port", "Local HTTP port for Float Pixel Deck.", 1024, 65000, _settings.NotifyPort, v => { _settings.NotifyPort = v; SaveAndNotify(); });
    }

    private void RenderGaming()
    {
        AddSectionHeader(_loc.T("Gaming").ToUpperInvariant());
        AddToggleRow(_loc.T("Gamer overlay in fullscreen games"), _loc.T("In a game the island becomes a slim strip with your FPS, CPU and GPU, or hides completely. Your mouse stays in the game."), _settings.GamerOverlay, v => { _settings.GamerOverlay = v; SaveAndNotify(); });
        AddSegmentedRow(_loc.T("Position"), _loc.T("Corner or center placement of the telemetry strip."), ["TopLeft", "TopCenter", "TopRight"], _settings.StripPosition, v => { _settings.StripPosition = v; SaveAndNotify(); });
        AddSliderRow("Strip opacity", _loc.T("Transparency of the gaming telemetry strip (%)."), 20, 100, _settings.StripOpacity, v => { _settings.StripOpacity = v; SaveAndNotify(); });

        AddSectionHeader(_loc.T("What the overlay shows").ToUpperInvariant());
        AddToggleRow("FPS", _loc.T("Show FPS counter pill on the game strip."), _settings.OverlayFps, v => { _settings.OverlayFps = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Frametime graph"), _loc.T("Show frame pacing in milliseconds."), _settings.OverlayFrametime, v => { _settings.OverlayFrametime = v; SaveAndNotify(); });
        AddToggleRow("CPU", _loc.T("Show live CPU usage in Widgets and compact strip."), _settings.OverlayCpu, v => { _settings.OverlayCpu = v; SaveAndNotify(); });
        AddToggleRow("GPU", _loc.T("Show live GPU Engine utilization."), _settings.OverlayGpu, v => { _settings.OverlayGpu = v; SaveAndNotify(); });
        AddToggleRow("RAM", _loc.T("Show memory percentage and GB usage."), _settings.OverlayRam, v => { _settings.OverlayRam = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Network"), _loc.T("Show download speed pill on the game strip."), _settings.OverlayNetwork, v => { _settings.OverlayNetwork = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Upload"), _loc.T("Show upload speed pill on the game strip."), _settings.OverlayUpload, v => { _settings.OverlayUpload = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Clock"), _loc.T("Show time on the game strip."), _settings.OverlayClock, v => { _settings.OverlayClock = v; SaveAndNotify(); });
        AddToggleRow(_loc.T("Network speed in bits"), _loc.T("Show Mbps/Kbps instead of MB/s and KB/s."), _settings.NetworkInBits, v => { _settings.NetworkInBits = v; SaveAndNotify(); });
    }

    private void RenderAgents()
    {
        AddSectionHeader(_loc.T("ON THE ISLAND").ToUpperInvariant());
        AddToggleRow(
            _loc.T("Show AI agents"),
            _loc.T("Claude Code, Codex, Antigravity, Hermes and your own agents on the island: the pill shows what an agent is doing, a notice says when it needs you, and the Agents tab lists every session. Click one to bring its terminal forward."),
            _settings.AgentsEnabled,
            v => { _settings.AgentsEnabled = v; SaveAndNotify(); });
        AddToggleRow(
            _loc.T("Tell me when one finishes"),
            _loc.T("A notice when an agent ends its turn, not only when it needs you."),
            _settings.AgentsNotifyDone,
            v => { _settings.AgentsNotifyDone = v; SaveAndNotify(); });

        AddSectionHeader(_loc.T("AGENTS").ToUpperInvariant());
        var svc = new AgentMonitorService();

        bool claudeConnected = svc.IsAgentHooksConnected(AgentKind.Claude);
        AddActionRow(
            "Claude Code",
            claudeConnected
                ? $"{_loc.T("Connected")} · {AgentMonitorService.ClaudeSettingsPath}"
                : _loc.T("Connect writes only NotchPixel's entries into that agent's own file, after keeping a copy of it beside the file (.notchpixel-backup)."),
            _loc.T(claudeConnected ? "Disconnect" : "Connect"),
            () =>
            {
                _ = claudeConnected
                    ? svc.DisconnectAgentHooks(AgentKind.Claude)
                    : svc.ConnectAgentHooks(AgentKind.Claude, _settings.NotifyPort);
                RenderCategory("AI agents");
            });

        bool codexConnected = svc.IsAgentHooksConnected(AgentKind.Codex);
        AddActionRow(
            "Codex CLI",
            codexConnected
                ? $"{_loc.T("Connected")} · {_loc.T("One more step in Codex")} (/hooks -> T)"
                : $"{_loc.T("Reports to http://127.0.0.1:{0}/agent", _settings.NotifyPort)} · ~/.codex/hooks.json",
            _loc.T(codexConnected ? "Disconnect" : "Connect"),
            () =>
            {
                _ = codexConnected
                    ? svc.DisconnectAgentHooks(AgentKind.Codex)
                    : svc.ConnectAgentHooks(AgentKind.Codex, _settings.NotifyPort);
                RenderCategory("AI agents");
            });

        AddInfoRow(
            "Antigravity",
            $"{_loc.T("Connected")} · Real-time brain transcript & IDE window tracking");

        AddSectionHeader(_loc.T("YOUR OWN AGENTS").ToUpperInvariant());
        AddInfoRow(
            _loc.T("Custom agent"),
            _loc.T("Reports to http://127.0.0.1:{0}/agent?source=custom&name={1}", _settings.NotifyPort, "my-agent"));

        var addRow = CreateSettingRowGrid(
            _loc.T("Add an agent"),
            _loc.T("A harness or a script of your own: add it by name, paste its lines into it, and it shows on the island like Claude Code does. Only the names here are heard."));
        var addControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var customBox = CreateStyledTextBox(string.Empty, 175);
        var addBtn = new Button
        {
            Content = _loc.T("Add"),
            Style = (Style)FindResource("SettingsActionBtnStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        addBtn.Click += (_, _) =>
        {
            string val = customBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(val) &&
                !_settings.CustomAgents.Any(a => string.Equals(a, val, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.CustomAgents.Add(val);
                SaveAndNotify();
                RenderCategory("AI agents");
            }
        };
        addControls.Children.Add(customBox);
        addControls.Children.Add(addBtn);
        Grid.SetColumn(addControls, 1);
        addRow.Children.Add(addControls);
        AddSettingRow(addRow);

        foreach (var custom in _settings.CustomAgents.ToList())
        {
            string agentName = custom;
            var row = CreateSettingRowGrid(
                agentName,
                AgentMonitorService.BuildCustomAgentSnippet(agentName, _settings.NotifyPort));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var copyBtn = new Button
            {
                Content = "Copy",
                Style = (Style)FindResource("SettingsActionBtnStyle"),
                Margin = new Thickness(0, 0, 6, 0)
            };
            copyBtn.Click += (_, _) =>
            {
                try { Clipboard.SetText(AgentMonitorService.BuildCustomAgentSnippet(agentName, _settings.NotifyPort)); } catch { }
            };
            var testBtn = new Button
            {
                Content = _loc.T("Test"),
                Style = (Style)FindResource("SettingsActionBtnStyle"),
                Margin = new Thickness(0, 0, 6, 0)
            };
            testBtn.Click += (_, _) =>
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                        string uri = $"http://127.0.0.1:{_settings.NotifyPort}/agent?source=custom&name={Uri.EscapeDataString(agentName)}";
                        using var body = new System.Net.Http.StringContent(
                            "{\"event\":\"PreToolUse\",\"tool\":\"Edit\",\"detail\":\"Program.cs\"}",
                            System.Text.Encoding.UTF8,
                            "application/json");
                        await client.PostAsync(uri, body);
                    }
                    catch { }
                });
            };
            var delBtn = new Button
            {
                Content = _loc.T("Remove"),
                Style = (Style)FindResource("SettingsActionBtnStyle")
            };
            delBtn.Click += (_, _) =>
            {
                _settings.CustomAgents.Remove(agentName);
                SaveAndNotify();
                RenderCategory("AI agents");
            };
            actions.Children.Add(copyBtn);
            actions.Children.Add(testBtn);
            actions.Children.Add(delBtn);
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);
            AddSettingRow(row);
        }
    }

    private void RenderTools()
    {
        AddSectionHeader(_loc.T("Tools").ToUpperInvariant());
        AddToggleRow(_loc.T("Time left"), _loc.T("Windows' estimate under the percentage in the battery HUD."), _settings.BatteryEstimate, v => { _settings.BatteryEstimate = v; SaveAndNotify(); });

        AddTextInputRow(_loc.T("Note"), _loc.T("Persistent quick note synced with the Widgets panel."), _settings.NoteText, _loc.T("Done"), val =>
        {
            _settings.NoteText = val;
            SaveAndNotify();
        });

        AddSectionHeader(_loc.T("Snippets").ToUpperInvariant());
        var addRow = CreateSettingRowGrid(_loc.T("Snippets"), _loc.T("Bookmark a text card, or add snippets in Settings."));
        var addControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var snippetBox = CreateStyledTextBox(string.Empty, 190);
        var addBtn = new Button
        {
            Content = _loc.T("Add"),
            Style = (Style)Application.Current.FindResource("PillBtnStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        addBtn.Click += (_, _) =>
        {
            var text = snippetBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!_settings.Snippets.Any(s => string.Equals(s?.Trim(), text, StringComparison.Ordinal)))
            {
                _settings.Snippets.Add(text);
                SaveAndNotify();
                RenderCategory(_activeCategory);
            }
        };
        addControls.Children.Add(snippetBox);
        addControls.Children.Add(addBtn);
        Grid.SetColumn(addControls, 1);
        addRow.Children.Add(addControls);
        AddSettingRow(addRow);

        if (_settings.Snippets.Count == 0)
        {
            AddInfoRow(_loc.T("No snippets yet"), _loc.T("Bookmark a text card, or add snippets in Settings."));
        }
        else
        {
            foreach (var snippet in _settings.Snippets.ToList())
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new TextBlock
                {
                    Text = snippet,
                    Foreground = ResBrush("TextSecondaryBrush"),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                });

                var removeBtn = new Button
                {
                    Content = _loc.T("Remove"),
                    Style = (Style)Application.Current.FindResource("PillBtnStyle")
                };
                var captured = snippet;
                removeBtn.Click += (_, _) =>
                {
                    _settings.Snippets.Remove(captured);
                    SaveAndNotify();
                    RenderCategory(_activeCategory);
                };
                Grid.SetColumn(removeBtn, 1);
                row.Children.Add(removeBtn);
                AddSettingRow(row);
            }
        }

        AddSectionHeader("STORAGE");
        AddInfoRow("AppData", SettingsStore.AppDataDirectory);
        var openBtn = new Button
        {
            Content = _loc.T("Open file location"),
            Style = (Style)Application.Current.FindResource("PillBtnStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        openBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.AppDataDirectory) { UseShellExecute = true });
        };
        ContentHost.Children.Add(openBtn);
    }

    private void RenderKeys()
    {
        AddSectionHeader(_loc.T("Keys").ToUpperInvariant());
        AddInfoRow(_loc.T("Open or close the island"), "Ctrl + Alt + N");
        AddInfoRow(_loc.T("Shelf"), _loc.T("Drop files here"));
        AddInfoRow(_loc.T("Note"), "Ctrl + Enter (Save) · Esc (Cancel)");
    }

    private void RenderAbout()
    {
        AddSectionHeader(_loc.T("About").ToUpperInvariant());
        var card = new Border
        {
            Background = ResBrush("FreeBadgeBgBrush"),
            BorderBrush = ResBrush("FreeBadgeBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = ResCornerRadius("RadiusCard"),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 2, 0, 12)
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = FreeEditionEntitlement.Instance.EditionName,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ResBrush("ClipboardImageAccentBrush")
        });
        sp.Children.Add(new TextBlock
        {
            Text = "All features permanently unlocked. Zero subscriptions, zero trials, zero Store license checks.",
            FontSize = 12.5,
            Foreground = ResBrush("FreeBadgeTextBrush"),
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        card.Child = sp;
        ContentHost.Children.Add(card);

        AddInfoRow("Settings Storage", SettingsStore.SettingsPath);
        var openBtn = new Button
        {
            Content = _loc.T("Open file location"),
            Style = (Style)Application.Current.FindResource("PillBtnStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        openBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.AppDataDirectory) { UseShellExecute = true });
        };
        ContentHost.Children.Add(openBtn);
    }

    private bool GetExtraBool(string key, bool defaultValue)
    {
        if (_settings.ExtraFields is not null &&
            _settings.ExtraFields.TryGetValue(key, out var el))
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
        }
        return defaultValue;
    }

    private void SetExtraBool(string key, bool value)
    {
        _settings.ExtraFields ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        _settings.ExtraFields[key] = JsonSerializer.SerializeToElement(value);
    }

    private string GetExtraString(string key, string defaultValue)
    {
        if (_settings.ExtraFields is not null &&
            _settings.ExtraFields.TryGetValue(key, out var el) &&
            el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (!string.IsNullOrWhiteSpace(s)) return s;
        }
        return defaultValue;
    }

    private void SetExtraString(string key, string value)
    {
        _settings.ExtraFields ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        _settings.ExtraFields[key] = JsonSerializer.SerializeToElement(value);
    }

    private static BitmapSource GetOrCreateHsvWheelBitmap()
    {
        if (s_hsvWheelBitmap is not null) return s_hsvWheelBitmap;

        const int size = ColorWheelSize;
        int stride = size * 4;
        byte[] pixels = new byte[size * stride];
        double center = size * 0.5;

        for (int y = 0; y < size; y++)
        {
            double dy = y + 0.5 - center;
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - center;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist > ColorWheelRadius + 0.5) continue;

                double sat = Math.Min(1.0, dist / ColorWheelRadius);
                double hue = (Math.Atan2(dy, dx) * (180.0 / Math.PI) + 360.0) % 360.0;
                var col = HsvToColor(hue, sat, 1.0);
                double alpha = dist <= ColorWheelRadius - 0.5
                    ? 1.0
                    : Math.Clamp(ColorWheelRadius + 0.5 - dist, 0.0, 1.0);

                int idx = y * stride + x * 4;
                pixels[idx + 0] = (byte)Math.Round(col.B * alpha);
                pixels[idx + 1] = (byte)Math.Round(col.G * alpha);
                pixels[idx + 2] = (byte)Math.Round(col.R * alpha);
                pixels[idx + 3] = (byte)Math.Round(alpha * 255.0);
            }
        }

        var bmp = new WriteableBitmap(size, size, 96, 96, PixelFormats.Pbgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, size, size), pixels, stride, 0);
        bmp.Freeze();
        s_hsvWheelBitmap = bmp;
        return bmp;
    }

    private static bool TryParseHexColor(string? hex, out Color color)
    {
        color = Colors.White;
        if (string.IsNullOrWhiteSpace(hex)) return false;

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(clean.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(clean.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            color = Color.FromRgb(r, g, b);
            return true;
        }

        if (clean.Length == 8 &&
            byte.TryParse(clean.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8) &&
            byte.TryParse(clean.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8) &&
            byte.TryParse(clean.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
        {
            color = Color.FromRgb(r8, g8, b8);
            return true;
        }

        return false;
    }

    private static string FormatHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static (double Hue, double Saturation, double Value) ColorToHsv(Color c)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double hue = 0.0;
        if (delta > 0.0001)
        {
            if (max == r)
                hue = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g)
                hue = 60.0 * ((b - r) / delta + 2.0);
            else
                hue = 60.0 * ((r - g) / delta + 4.0);

            if (hue < 0.0) hue += 360.0;
        }

        double sat = max <= 0.0001 ? 0.0 : delta / max;
        return (hue, sat, max);
    }

    private static Color HsvToColor(double hue, double saturation, double value)
    {
        double h = ((hue % 360.0) + 360.0) % 360.0;
        double s = Math.Clamp(saturation, 0.0, 1.0);
        double v = Math.Clamp(value, 0.0, 1.0);

        double c = v * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = v - c;

        (double r1, double g1, double b1) = h switch
        {
            < 60.0 => (c, x, 0.0),
            < 120.0 => (x, c, 0.0),
            < 180.0 => (0.0, c, x),
            < 240.0 => (0.0, x, c),
            < 300.0 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return Color.FromRgb(
            (byte)Math.Round((r1 + m) * 255.0),
            (byte)Math.Round((g1 + m) * 255.0),
            (byte)Math.Round((b1 + m) * 255.0));
    }
}
