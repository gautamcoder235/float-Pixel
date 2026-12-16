using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatPixel.Core.Localization;
using FloatPixel.Core.Services;
using FloatPixel.Helpers;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatPixel.Views.Panels;

public partial class MediaPanelView : UserControl
{
    private static readonly BitmapImage DefaultLogoBitmap = CreateDefaultLogoBitmap();

    private readonly List<Border> _dots = new();
    private bool _suppressVolumeEvent;
    private bool _isDraggingVolume;
    private DateTimeOffset _lastVolumeDragUtc = DateTimeOffset.MinValue;
    private bool _isScrubbing;
    private bool _isMuted;
    private Brush? _lastActiveBrush;
    private string? _lastTrackSignature;
    private ImageSource? _lastAlbumArt;

    private static BitmapImage CreateDefaultLogoBitmap()
    {
        var bmp = new BitmapImage(new Uri("pack://application:,,,/Assets/logo-128.png"));
        bmp.Freeze();
        return bmp;
    }

    public event EventHandler? PreviousClicked;
    public event EventHandler? PlayPauseClicked;
    public event EventHandler? NextClicked;
    public event EventHandler<int>? VolumeChanged;
    public event EventHandler<double>? SeekRequested;
    public event EventHandler? MusicMuteToggled;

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

    public void UpdateMedia(MediaStateSnapshot media, Brush activeBrush, ImageSource? albumArt, Brush? albumTint, LocalizationService loc)
    {
        _lastActiveBrush = activeBrush;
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
            MediaAlbumImg.Opacity = media.IsPlaying ? 1.0 : 0.72;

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
            else if (albumArt is null && _lastAlbumArt is not null)
            {
                _lastAlbumArt = null;
                MediaAlbumImg.Source = DefaultLogoBitmap;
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
                    MediaElapsedText.Text = "0:00";
                    MediaRemainingText.Text = "-0:00";
                }
            }
        }
        else
        {
            MediaTitleText.Text = loc.T("Nothing playing");
            MediaArtistText.Text = loc.T("Play Spotify, YouTube, or any media");
            MediaPlayPauseIcon.Data = (Geometry)System.Windows.Application.Current.FindResource("Lucide_Play");
            MediaArtistText.Foreground = (Brush)System.Windows.Application.Current.FindResource("TextMutedBrush");
            MediaBadgeBox.Background = (Brush)System.Windows.Application.Current.FindResource("MediaDefaultBadgeBrush");
            MediaAlbumImg.Opacity = 1.0;
            if (_lastAlbumArt is not null || !ReferenceEquals(MediaAlbumImg.Source, DefaultLogoBitmap))
            {
                _lastAlbumArt = null;
                MediaAlbumImg.Source = DefaultLogoBitmap;
            }
            if (trackChanged && IsVisible && IsLoaded)
            {
                SmoothReveal.Reveal(MediaTitleText, 0, 190, offsetY: 6.0, startScale: 1.0);
                SmoothReveal.Reveal(MediaArtistText, 24, 190, offsetY: 6.0, startScale: 1.0);
            }
            if (!_isScrubbing)
            {
                UpdateDotProgress(0, activeBrush);
                MediaElapsedText.Text = "0:00";
                MediaRemainingText.Text = "-0:00";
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
