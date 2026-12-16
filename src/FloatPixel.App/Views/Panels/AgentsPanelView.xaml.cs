using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class AgentsPanelView : UserControl
{
    private readonly List<TextBlock> _elapsedLabels = new();
    private string _lastStructureSignature = string.Empty;
    private bool _wasEmpty = true;

    public event EventHandler? RefreshRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler<IntPtr>? FocusAgentWindowRequested;

    public AgentsPanelView()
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
                SmoothReveal.Reveal(EmptyState, 0, 210, offsetY: 8.0, startScale: 0.96);
            }
            else if (AgentsListPanel.Children.Count > 0)
            {
                SmoothReveal.StaggerChildren(
                    AgentsListPanel,
                    stepMs: 22,
                    maxTotalStaggerMs: 130,
                    durationMs: 220,
                    offsetY: 10.0,
                    startScale: 0.96);
            }
        }
        else
        {
            SmoothReveal.SnapVisible(EmptyState);
            SmoothReveal.SnapChildren(AgentsListPanel);
        }
    }

    public void Refresh(IReadOnlyList<AgentActivityItem> active, LocalizationService loc)
    {
        int workingCount = active.Count(a => a.State == AgentState.Working);
        int waitingCount = active.Count(a => a.State == AgentState.Waiting);
        AgentsCountText.Text = workingCount > 0
            ? loc.T("{0} working", workingCount)
            : active.Count > 0 ? loc.T("{0} sessions, all quiet", active.Count) : loc.T("{0} working", 0);
        AgentsWaitingBadge.Visibility = waitingCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        AgentsWaitingText.Text = waitingCount == 1 ? loc.T("Needs you") : $"{waitingCount} · {loc.T("Needs you")}";

        EmptyTitleText.Text = loc.T("No agents running");
        EmptySubText.Text = loc.T("Start Claude Code, Codex, Antigravity or Hermes and it shows up here.");
        RefreshAgentsBtn.Content = loc.T("Refresh");
        OpenAgentsSettingsBtn.Content = loc.T("AI agents");
        ConnectHooksBtn.Content = loc.T("Connect");

        bool empty = active.Count == 0;
        // Include live action & counters so instant step transitions update immediately in-place.
        string sig = string.Join("|", active.Select(a =>
            $"{a.Name}:{a.Workspace}:{a.State}:{a.CurrentAction}:{a.EditedCount}:{a.ReadCount}:{a.CommandCount}:{a.SearchCount}:{a.WindowHwnd}"));
        bool structureChanged = !string.Equals(sig, _lastStructureSignature, StringComparison.Ordinal);
        bool stateChanged = _wasEmpty != empty;

        if (!structureChanged && !stateChanged && !empty && _elapsedLabels.Count == active.Count)
        {
            for (int i = 0; i < active.Count; i++)
            {
                _elapsedLabels[i].Text = active[i].ElapsedLabel;
            }
            return;
        }

        if (!structureChanged && !stateChanged && empty)
        {
            return;
        }

        _lastStructureSignature = sig;
        _wasEmpty = empty;

        if (IsVisible && IsLoaded && stateChanged)
        {
            SmoothReveal.CrossSwap(
                empty ? AgentsScroll : EmptyState,
                empty ? EmptyState : AgentsScroll,
                durationMs: 200,
                offsetY: 8.0);
        }
        else
        {
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            AgentsScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!IsVisible || !IsLoaded)
            {
                SmoothReveal.SnapVisible(EmptyState);
                SmoothReveal.SnapVisible(AgentsScroll);
            }
        }

        AgentsListPanel.Children.Clear();
        _elapsedLabels.Clear();

        if (empty) return;

        var cardRadius = (CornerRadius)System.Windows.Application.Current.FindResource("RadiusCard");
        var white = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");
        var accent = (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");
        var statusBlue = (Brush)System.Windows.Application.Current.FindResource("AgentStatusBlueBrush");
        var muted = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
        var subtle = (Brush)System.Windows.Application.Current.FindResource("TextSubtleBrush");
        var mono = (FontFamily)System.Windows.Application.Current.FindResource("ActiveTimeFont");

        foreach (var ag in active)
        {
            System.Windows.Media.Color dotColor = ag.State switch
            {
                AgentState.Waiting => System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B),
                AgentState.Error => System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44),
                AgentState.Done => System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8),
                _ => System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8)
            };
            Brush stateDotBrush = new SolidColorBrush(dotColor);
            stateDotBrush.Freeze();

            Brush actionFg = ag.State switch
            {
                AgentState.Waiting => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFD, 0xE6, 0x8A)),
                AgentState.Error => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFC, 0xA5, 0xA5)),
                AgentState.Done => muted,
                _ => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x93, 0xC5, 0xFD))
            };
            if (actionFg is SolidColorBrush sAction && !sAction.IsFrozen) sAction.Freeze();

            string seedHex = ag.State == AgentState.Waiting
                ? "#F59E0B"
                : ag.Kind switch
                {
                    AgentKind.Claude => "#E07A4B",
                    AgentKind.Codex => "#10B981",
                    AgentKind.Antigravity => "#6366F1",
                    _ => "#38BDF8"
                };
            var palette = ShortcutVisualHelper.ResolveBrandStyle(ag.Name, ag.Name, seedHex);
            var (agentIconBmp, _) = ShortcutVisualHelper.ResolveAppNotificationVisual(ag.Name, null);

            var cardHost = new Grid
            {
                Margin = new Thickness(0, 0, 0, 9),
                ClipToBounds = false
            };

            var glowHalo = new Border
            {
                Margin = new Thickness(-6),
                CornerRadius = new CornerRadius(17),
                Background = ShortcutVisualHelper.CreateHoverGlowBrush(ag.State == AgentState.Waiting ? dotColor : palette.Glow),
                Opacity = 0.0,
                IsHitTestVisible = false
            };
            cardHost.Children.Add(glowHalo);

            var cardScale = new ScaleTransform(1.0, 1.0);
            var rowBorderBrush = ag.State == AgentState.Waiting
                ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x7A, 0xF5, 0x9E, 0x0B))
                : new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
            rowBorderBrush.Freeze();

            var row = new Border
            {
                Background = ShortcutVisualHelper.CreateOpaqueGradient(palette.Start, palette.Mid, palette.End),
                BorderBrush = rowBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = cardRadius,
                ClipToBounds = true,
                Cursor = ag.WindowHwnd != IntPtr.Zero ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = cardScale,
                ToolTip = ag.WindowHwnd != IntPtr.Zero
                    ? $"{ag.Name} — {loc.T("Open its window")}"
                    : $"{ag.Name} · {loc.T(ag.Status)}"
            };

            var cardLayer = new Grid();
            var sheen = new Border
            {
                IsHitTestVisible = false,
                Opacity = 0.0,
                Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF),
                    System.Windows.Media.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF),
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(0.9, 0.8))
            };
            cardLayer.Children.Add(sheen);

            var contentRow = new Grid { Margin = new Thickness(11, 9, 11, 9) };
            contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Large Agent Avatar + Live State Indicator Dot
            var avatarHost = new Grid
            {
                Width = 40,
                Height = 40,
                Margin = new Thickness(0, 0, 11, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var avatarBox = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x36, 0x00, 0x00, 0x00)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1)
            };
            if (agentIconBmp is not null)
            {
                var iconImg = new System.Windows.Controls.Image
                {
                    Source = agentIconBmp,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(4),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
                avatarBox.Child = iconImg;
            }
            else if (System.Windows.Application.Current.TryFindResource("Lucide_Terminal") is Geometry termGeo)
            {
                avatarBox.Child = new System.Windows.Shapes.Path
                {
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform,
                    Stroke = white,
                    StrokeThickness = 1.8,
                    Data = termGeo,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            avatarHost.Children.Add(avatarBox);

            var badgeDot = new Border
            {
                Width = 11,
                Height = 11,
                CornerRadius = new CornerRadius(999),
                Background = stateDotBrush,
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x10, 0x12, 0x18)),
                BorderThickness = new Thickness(2),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -2, -2)
            };
            avatarHost.Children.Add(badgeDot);
            contentRow.Children.Add(avatarHost);

            var outer = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(outer, 1);

            // Row 1: Workspace + Agent Name Tag | Status Pill + Elapsed Timer
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleWrap = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleWrap.Children.Add(new TextBlock
            {
                Text = ag.Workspace,
                Foreground = white,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                MaxWidth = 160,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleWrap.Children.Add(new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x2E, 0x00, 0x00, 0x00)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = ag.Name,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold
                }
            });
            topGrid.Children.Add(titleWrap);

            var rightMeta = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(rightMeta, 1);

            rightMeta.Children.Add(new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x2A, dotColor.R, dotColor.G, dotColor.B)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, dotColor.R, dotColor.G, dotColor.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = loc.T(ag.Status),
                    Foreground = actionFg,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold
                }
            });

            var elapsedText = new TextBlock
            {
                Text = ag.ElapsedLabel,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xE2, 0xFF, 0xFF, 0xFF)),
                FontFamily = mono,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            _elapsedLabels.Add(elapsedText);

            rightMeta.Children.Add(new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x36, 0x00, 0x00, 0x00)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 2, 6, 2),
                Child = elapsedText
            });
            topGrid.Children.Add(rightMeta);
            outer.Children.Add(topGrid);

            // Row 2: Instant live tool/step action line
            string actionDisplay = !string.IsNullOrWhiteSpace(ag.CurrentAction)
                ? ag.CurrentAction
                : loc.T(ag.Status);
            var actionRow = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 0)
            };
            string toolIconKey = ag.ToolKind switch
            {
                AgentToolKind.Searching => "Lucide_Search",
                AgentToolKind.Web => "Lucide_Globe",
                AgentToolKind.Asking => "Lucide_Message",
                _ => "Lucide_Terminal"
            };
            if (System.Windows.Application.Current.TryFindResource(toolIconKey) is Geometry tGeo)
            {
                actionRow.Children.Add(new System.Windows.Shapes.Path
                {
                    Width = 11,
                    Height = 11,
                    Stretch = Stretch.Uniform,
                    Stroke = actionFg,
                    StrokeThickness = 1.75,
                    Data = tGeo,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            actionRow.Children.Add(new TextBlock
            {
                Text = actionDisplay,
                Foreground = actionFg,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                MaxWidth = 370,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            outer.Children.Add(actionRow);

            // Row 3: Live counters & detail summary (only shown when telemetry/counters exist)
            var metrics = new List<string>(4);
            if (ag.EditedCount > 0) metrics.Add(ag.EditedCount == 1 ? loc.T("Edited {0}", 1) : loc.T("Edited {0} files", ag.EditedCount));
            if (ag.ReadCount > 0) metrics.Add(ag.ReadCount == 1 ? loc.T("1 file read") : loc.T("{0} files read", ag.ReadCount));
            if (ag.CommandCount > 0) metrics.Add(ag.CommandCount == 1 ? loc.T("1 command") : loc.T("{0} commands", ag.CommandCount));
            if (ag.SearchCount > 0) metrics.Add(ag.SearchCount == 1 ? loc.T("1 search") : loc.T("{0} searches", ag.SearchCount));
            if (metrics.Count > 0 || !string.IsNullOrWhiteSpace(ag.SourceTag))
            {
                string counterLine = metrics.Count > 0
                    ? string.Join(" · ", metrics)
                    : ag.DetailLine;
                if (!string.IsNullOrWhiteSpace(ag.SourceTag) && metrics.Count > 0)
                {
                    counterLine = $"{counterLine} · {ag.SourceTag}";
                }
                if (!string.IsNullOrWhiteSpace(counterLine))
                {
                    outer.Children.Add(new TextBlock
                    {
                        Text = counterLine,
                        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
                        FontSize = 10.5,
                        Margin = new Thickness(0, 3, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }
            }

            contentRow.Children.Add(outer);
            cardLayer.Children.Add(contentRow);
            row.Child = cardLayer;
            cardHost.Children.Add(row);

            ShortcutVisualHelper.AttachHoverGlow(row, glowHalo, sheen, cardScale, row);
            if (ag.WindowHwnd != IntPtr.Zero)
            {
                IntPtr hwnd = ag.WindowHwnd;
                row.MouseLeftButtonUp += (_, _) => FocusAgentWindowRequested?.Invoke(this, hwnd);
            }

            AgentsListPanel.Children.Add(cardHost);
        }

        if (IsVisible && IsLoaded)
        {
            SmoothReveal.StaggerChildren(
                AgentsListPanel,
                stepMs: 20,
                maxTotalStaggerMs: 120,
                durationMs: 210,
                offsetY: 8.0,
                startScale: 0.97);
        }
    }

    private void RefreshAgentsBtn_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);
    private void OpenAgentsSettingsBtn_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
