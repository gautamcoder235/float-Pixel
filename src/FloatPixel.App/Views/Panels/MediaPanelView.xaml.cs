using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class MediaPanelView : UserControl
{
    private readonly List<Border> _dots = new();
    private bool _suppressVolumeEvent;
    private bool _isDraggingVolume;
    private DateTimeOffset _lastVolumeDragUtc = DateTimeOffset.MinValue;
    private bool _showLyricsInfo;
    private bool _isScrubbing;
    private bool _isMuted;
    private Brush? _lastActiveBrush;
    private LocalizationService? _lastLoc;
    private string? _lastActiveLyricLine;
    private string? _lastLyricsStatusKey;
    private string? _lastTrackSignature;
    private ImageSource? _lastAlbumArt;

    public event EventHandler? PreviousClicked;
    public event EventHandler? PlayPauseClicked;
    public event EventHandler? NextClicked;
    public event EventHandler<int>? VolumeChanged;
    public event EventHandler<double>? SeekRequested;
    public event EventHandler? MusicMuteToggled;
    public event EventHandler? LyricsToggled;

    public MediaPanelView()
    {
        InitializeComponent();
        BuildDotBar();
        IsVisibleChanged += OnVisibilityChanged;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (Content is Grid outerGrid && outerGrid.Children.Count > 0 && outerGrid.Children[0] is Grid innerGrid)
        {
            if (e.NewValue is true)
            {
                SmoothReveal.StaggerChildren(innerGrid, stepMs: 22, maxTotalStaggerMs: 88, durationMs: 220, offsetY: 9.0, startScale: 0.97);
            }
            else
            {
                SmoothReveal.SnapChildren(innerGrid);
                if (!_showLyricsInfo && LyricsBanner.Visibility == Visibility.Visible)
                {
                    SmoothReveal.SnapVisible(LyricsBanner);
                    LyricsBanner.Visibility = Visibility.Collapsed;
                }
            }
        }
    }

    private void BuildDotBar()
    {
        MusicDotsBar.Children.Clear();
        _dots.Clear();
        var inactiveBrush = (Brush)System.Windows.Application.Current.FindResource("TrackInactiveBrush");
        for (int i = 0; i < 48; i++)
        {
            var scale = new ScaleTransform(1.0, 0.5);
            var dot = new Border
            {
                Width = 3,
                Height = 10,
                CornerRadius = new CornerRadius(1.5),
                Background = inactiveBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = scale
            };
            _dots.Add(dot);
            MusicDotsBar.Children.Add(dot);
        }
    }

    public void UpdateVolume(int percent)
    {
        if (_isDraggingVolume || (DateTimeOffset.UtcNow - _lastVolumeDragUtc).TotalMilliseconds < 650)
        {
            return;
        }
        _suppressVolumeEvent = true;
        MusicVolumeSlider.Value = percent;
        _suppressVolumeEvent = false;
    }

    public void SetMuted(bool isMuted)
    {
        _isMuted = isMuted;
        MusicMuteIcon.Data = (Geometry)System.Windows.Application.Current.FindResource(isMuted ? "Lucide_VolumeX" : "Lucide_Volume2");
        MusicMuteIcon.Stroke = (Brush)System.Windows.Application.Current.FindResource(isMuted ? "DangerDotBrush" : "TextMutedBrush");
    }

    public void SetLyrics(string? activeLine, string? statusKey)
    {
        _lastActiveLyricLine = activeLine;
        _lastLyricsStatusKey = statusKey;

        if (!string.IsNullOrWhiteSpace(activeLine))
        {
            bool lineChanged = !string.Equals(LyricsActiveText.Text, activeLine, StringComparison.Ordinal);
            bool wasVisible = LyricsActiveText.Visibility == Visibility.Visible;
            LyricsActiveText.Text = activeLine;
            if (!wasVisible)
            {
                SmoothReveal.ShowAnimated(LyricsActiveText, 180, offsetY: 5.0, startScale: 0.98, allowHitTest: false);
            }
            else if (lineChanged && IsVisible && IsLoaded)
            {
                SmoothReveal.Reveal(LyricsActiveText, 0, 170, offsetY: 5.0, startScale: 1.0);
            }
            LyricsStatusText.Visibility = Visibility.Collapsed;
            LyricsLinesList.Visibility = Visibility.Collapsed;
            if (_showLyricsInfo)
            {
                LyricsStatusText.Text = activeLine;
                LyricsStatusText.Visibility = Visibility.Visible;
                if (LyricsBanner.Visibility != Visibility.Visible)
                {
                    SmoothReveal.ShowAnimated(LyricsBanner, 200, offsetY: 6.0, startScale: 0.97);
                }
            }
            return;
        }

        LyricsActiveText.Text = string.Empty;
        if (LyricsActiveText.Visibility == Visibility.Visible)
        {
            SmoothReveal.HideAnimated(LyricsActiveText, 140, offsetY: 4.0, endScale: 0.98);
        }

        if (!string.IsNullOrWhiteSpace(statusKey))
        {
            var resolved = _lastLoc is not null ? _lastLoc.T(statusKey) : statusKey;
            LyricsStatusText.Text = resolved;
            LyricsStatusText.Visibility = Visibility.Visible;
            LyricsLinesList.Visibility = Visibility.Collapsed;
            if (_showLyricsInfo && LyricsBanner.Visibility != Visibility.Visible)
            {
                SmoothReveal.ShowAnimated(LyricsBanner, 200, offsetY: 6.0, startScale: 0.97);
            }
            else if (!_showLyricsInfo && LyricsBanner.Visibility == Visibility.Visible)
            {
                SmoothReveal.HideAnimated(LyricsBanner, 160, offsetY: 4.0, endScale: 0.97);
            }
        }
        else if (LyricsLinesList.Items.Count == 0 && LyricsBanner.Visibility == Visibility.Visible)
        {
            SmoothReveal.HideAnimated(LyricsBanner, 160, offsetY: 4.0, endScale: 0.97);
        }
    }

    public void SetPlainLyrics(IReadOnlyList<string> lines, string? statusKey = null)
    {
        LyricsLinesList.ItemsSource = lines;
        if (lines.Count > 0)
        {
            LyricsActiveText.Visibility = Visibility.Collapsed;
            LyricsStatusText.Visibility = Visibility.Collapsed;
            if (LyricsLinesList.Visibility != Visibility.Visible)
            {
                SmoothReveal.ShowAnimated(LyricsLinesList, 200, offsetY: 6.0, startScale: 0.98);
            }
            else if (IsVisible && IsLoaded)
            {
                SmoothReveal.FadeIn(LyricsLinesList, 0, 180);
            }
            if (_showLyricsInfo && LyricsBanner.Visibility != Visibility.Visible)
            {
                SmoothReveal.ShowAnimated(LyricsBanner, 200, offsetY: 6.0, startScale: 0.97);
            }
        }
        else
        {
            LyricsLinesList.Visibility = Visibility.Collapsed;
            SetLyrics(null, statusKey);
        }
    }

    public void UpdateMedia(MediaStateSnapshot media, Brush activeBrush, ImageSource? albumArt, Brush? albumTint, LocalizationService loc)
    {
        _lastActiveBrush = activeBrush;
        _lastLoc = loc;
        LyricsBtn.ToolTip = loc.T("Lyrics");
        MusicMuteBtn.ToolTip = loc.T(_isMuted ? "Muted" : "Mute");

        bool hasTrack = media.HasSession && !string.IsNullOrWhiteSpace(media.Title);
        string trackSig = hasTrack ? $"{media.Title}|{media.Artist}" : "__none__";
        bool trackChanged = _lastTrackSignature is not null && !string.Equals(_lastTrackSignature, trackSig, StringComparison.Ordinal);
        _lastTrackSignature = trackSig;

        if (hasTrack)
        {
            MediaTitleText.Text = media.Title;
            MediaArtistText.Text = string.IsNullOrWhiteSpace(media.Artist) ? media.SourceApp : media.Artist;
            MediaPlayPauseIcon.Data = (Geometry)System.Windows.Application.Current.FindResource(media.IsPlaying ? "Lucide_Pause" : "Lucide_Play");
            MediaArtistText.Foreground = albumTint ?? (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
            MediaBadgeBox.Background = albumTint ?? (Brush)System.Windows.Application.Current.FindResource("MediaDefaultBadgeBrush");

            if (albumArt is not null && !ReferenceEquals(albumArt, _lastAlbumArt))
            {
                bool hadArt = _lastAlbumArt is not null;
                _lastAlbumArt = albumArt;
                MediaAlbumImg.Source = albumArt;
                if (hadArt && IsVisible && IsLoaded)
                {
                    SmoothReveal.PulseImageChange(MediaAlbumImg, 230);
                }
            }

            if (trackChanged && IsVisible && IsLoaded)
            {
                SmoothReveal.Reveal(MediaTitleText, 0, 190, offsetY: 6.0, startScale: 1.0);
                SmoothReveal.Reveal(MediaArtistText, 24, 190, offsetY: 6.0, startScale: 1.0);
            }

            if (!_isScrubbing)
            {
                if (media.Duration > TimeSpan.Zero)
                {
                    UpdateDotProgress(media.Position.TotalSeconds / media.Duration.TotalSeconds, activeBrush);
                    MediaElapsedText.Text = FormatDuration(media.Position);
                    MediaRemainingText.Text = "-" + FormatDuration(media.Duration - media.Position);
                }
                else
                {
                    UpdateDotProgress(0, activeBrush);
                }
            }

            if (_showLyricsInfo && string.IsNullOrWhiteSpace(_lastActiveLyricLine) && string.IsNullOrWhiteSpace(_lastLyricsStatusKey) && LyricsLinesList.Items.Count == 0)
            {
                LyricsStatusText.Text = loc.T("No lyrics for this song");
                LyricsStatusText.Visibility = Visibility.Visible;
            }
        }
        else
        {
            MediaTitleText.Text = loc.T("Nothing playing");
            MediaArtistText.Text = loc.T("Play a song and its lyrics show up here.");
            MediaPlayPauseIcon.Data = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Play");
            MediaArtistText.Foreground = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
            if (trackChanged && IsVisible && IsLoaded)
            {
                SmoothReveal.Reveal(MediaTitleText, 0, 190, offsetY: 6.0, startScale: 1.0);
                SmoothReveal.Reveal(MediaArtistText, 24, 190, offsetY: 6.0, startScale: 1.0);
            }
            if (!_isScrubbing)
            {
                UpdateDotProgress(0, activeBrush);
            }

            if (_showLyricsInfo && string.IsNullOrWhiteSpace(_lastActiveLyricLine) && string.IsNullOrWhiteSpace(_lastLyricsStatusKey))
            {
                LyricsStatusText.Text = loc.T("Lyrics are off");
                LyricsStatusText.Visibility = Visibility.Visible;
            }
        }
    }

    private void UpdateDotProgress(double ratio, Brush activeBrush)
    {
        int activeCount = (int)Math.Round(Math.Clamp(ratio, 0, 1) * _dots.Count);
        var inactiveBrush = (Brush)System.Windows.Application.Current.FindResource("TrackInactiveBrush");
        var headBrush = (Brush)System.Windows.Application.Current.FindResource("TextPrimaryBrush");

        for (int i = 0; i < _dots.Count; i++)
        {
            bool isHead = i == activeCount - 1 && activeCount > 0;
            _dots[i].Background = isHead ? headBrush : (i < activeCount ? activeBrush : inactiveBrush);
            if (_dots[i].RenderTransform is ScaleTransform st)
            {
                double targetScaleY = isHead ? 1.0 : 0.5;
                if (Math.Abs(st.ScaleY - targetScaleY) > 0.01)
                {
                    st.ScaleY = targetScaleY;
                }
            }
        }
    }

    private static string FormatDuration(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private void MusicDotsBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (MusicDotsBar.ActualWidth <= 0) return;
        _isScrubbing = true;
        MusicDotsBar.CaptureMouse();
        ScrubToPoint(e.GetPosition(MusicDotsBar), emitSeek: false);
    }

    private void MusicDotsBar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isScrubbing || e.LeftButton != MouseButtonState.Pressed || MusicDotsBar.ActualWidth <= 0) return;
        ScrubToPoint(e.GetPosition(MusicDotsBar), emitSeek: false);
    }

    private void MusicDotsBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isScrubbing) return;
        _isScrubbing = false;
        if (MusicDotsBar.IsMouseCaptured) MusicDotsBar.ReleaseMouseCapture();
        if (MusicDotsBar.ActualWidth > 0)
        {
            ScrubToPoint(e.GetPosition(MusicDotsBar), emitSeek: true);
        }
    }

    private void ScrubToPoint(System.Windows.Point pos, bool emitSeek)
    {
        double ratio = Math.Clamp(pos.X / MusicDotsBar.ActualWidth, 0.0, 1.0);
        var activeBrush = _lastActiveBrush ?? (Brush)System.Windows.Application.Current.FindResource("ActiveAccentBrush");
        UpdateDotProgress(ratio, activeBrush);
        if (emitSeek)
        {
            SeekRequested?.Invoke(this, ratio);
        }
    }

    private void PrevBtn_Click(object sender, RoutedEventArgs e) => PreviousClicked?.Invoke(this, EventArgs.Empty);
    private void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => PlayPauseClicked?.Invoke(this, EventArgs.Empty);
    private void NextBtn_Click(object sender, RoutedEventArgs e) => NextClicked?.Invoke(this, EventArgs.Empty);

    private void MusicMuteBtn_Click(object sender, RoutedEventArgs e)
    {
        SetMuted(!_isMuted);
        MusicMuteToggled?.Invoke(this, EventArgs.Empty);
    }

    private void LyricsBtn_Click(object sender, RoutedEventArgs e)
    {
        _showLyricsInfo = !_showLyricsInfo;
        LyricsBtnIcon.Stroke = (Brush)System.Windows.Application.Current.FindResource(_showLyricsInfo ? "ActiveAccentBrush" : "TextMutedBrush");
        if (_showLyricsInfo)
        {
            if (LyricsLinesList.Items.Count > 0)
            {
                LyricsStatusText.Visibility = Visibility.Collapsed;
                LyricsLinesList.Visibility = Visibility.Visible;
            }
            else if (string.IsNullOrWhiteSpace(LyricsStatusText.Text))
            {
                LyricsStatusText.Text = _lastLoc?.T("Lyrics are off") ?? "Lyrics are off";
                LyricsStatusText.Visibility = Visibility.Visible;
            }
            SmoothReveal.ShowAnimated(LyricsBanner, 200, offsetY: 6.0, startScale: 0.97);
        }
        else
        {
            SmoothReveal.HideAnimated(LyricsBanner, 160, offsetY: 4.0, endScale: 0.97);
        }
        LyricsToggled?.Invoke(this, EventArgs.Empty);
    }

    private void MusicVolumeSlider_DragStart(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVolume = true;
        _lastVolumeDragUtc = DateTimeOffset.UtcNow;
    }

    private void MusicVolumeSlider_DragEnd(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isDraggingVolume = false;
        _lastVolumeDragUtc = DateTimeOffset.UtcNow;
    }

    private void MusicVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressVolumeEvent) return;
        _lastVolumeDragUtc = DateTimeOffset.UtcNow;
        VolumeChanged?.Invoke(this, (int)e.NewValue);
    }
}
