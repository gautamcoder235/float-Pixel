using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FloatPixel.Views;

public partial class SnipOverlayWindow : Window
{
    private readonly Bitmap _frozenBitmap;
    private readonly Rectangle _physicalBounds;
    private System.Windows.Point _startPoint;
    private bool _isDragging;

    public Bitmap? CapturedRegion { get; private set; }
    public BitmapSource? CapturedSource { get; private set; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    public SnipOverlayWindow(Bitmap frozenBitmap, Rectangle physicalBounds, string? hintText = null)
    {
        InitializeComponent();
        _frozenBitmap = frozenBitmap;
        _physicalBounds = physicalBounds;

        if (!string.IsNullOrWhiteSpace(hintText))
        {
            HintText.Text = hintText;
        }

        FrozenScreenImg.Source = ToBitmapSource(frozenBitmap);

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, new IntPtr(-1), _physicalBounds.Left, _physicalBounds.Top, _physicalBounds.Width, _physicalBounds.Height, 0x0040);
            }
            UpdateFullDim();
        };

        SizeChanged += (_, _) => UpdateFullDim();
        Loaded += (_, _) =>
        {
            Activate();
            Focus();
        };
    }

    private void UpdateFullDim()
    {
        DimFull.Width = Math.Max(0, OverlayCanvas.ActualWidth);
        DimFull.Height = Math.Max(0, OverlayCanvas.ActualHeight);
        Canvas.SetLeft(DimFull, 0);
        Canvas.SetTop(DimFull, 0);
    }

    private void Overlay_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }

    private void OverlayCanvas_RightClick(object sender, MouseButtonEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OverlayCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _startPoint = e.GetPosition(OverlayCanvas);
        _isDragging = true;
        OverlayCanvas.CaptureMouse();

        DimFull.Visibility = Visibility.Collapsed;
        DimTop.Visibility = Visibility.Visible;
        DimLeft.Visibility = Visibility.Visible;
        DimRight.Visibility = Visibility.Visible;
        DimBottom.Visibility = Visibility.Visible;
        SelectionRect.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
        HintPill.Visibility = Visibility.Collapsed;

        UpdateSelectionVisuals(_startPoint);
    }

    private void OverlayCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        UpdateSelectionVisuals(e.GetPosition(OverlayCanvas));
    }

    private void OverlayCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        OverlayCanvas.ReleaseMouseCapture();

        var end = e.GetPosition(OverlayCanvas);
        var logicalRect = MakeNormalizedRect(_startPoint, end);

        double canvasW = Math.Max(1.0, OverlayCanvas.ActualWidth);
        double canvasH = Math.Max(1.0, OverlayCanvas.ActualHeight);
        double scaleX = _frozenBitmap.Width / canvasW;
        double scaleY = _frozenBitmap.Height / canvasH;

        int px = Math.Clamp((int)Math.Floor(logicalRect.X * scaleX), 0, _frozenBitmap.Width - 1);
        int py = Math.Clamp((int)Math.Floor(logicalRect.Y * scaleY), 0, _frozenBitmap.Height - 1);
        int pw = Math.Clamp((int)Math.Ceiling(logicalRect.Width * scaleX), 0, _frozenBitmap.Width - px);
        int ph = Math.Clamp((int)Math.Ceiling(logicalRect.Height * scaleY), 0, _frozenBitmap.Height - py);

        if (pw < 8 || ph < 8)
        {
            DialogResult = false;
            Close();
            return;
        }

        var crop = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(crop))
        {
            g.DrawImage(_frozenBitmap, new Rectangle(0, 0, pw, ph), new Rectangle(px, py, pw, ph), GraphicsUnit.Pixel);
        }

        CapturedRegion = crop;
        CapturedSource = ToBitmapSource(crop);
        DialogResult = true;
        Close();
    }

    private void UpdateSelectionVisuals(System.Windows.Point current)
    {
        double cw = Math.Max(1.0, OverlayCanvas.ActualWidth);
        double ch = Math.Max(1.0, OverlayCanvas.ActualHeight);
        var r = MakeNormalizedRect(_startPoint, current);

        double x = Math.Clamp(r.X, 0, cw);
        double y = Math.Clamp(r.Y, 0, ch);
        double right = Math.Clamp(r.Right, 0, cw);
        double bottom = Math.Clamp(r.Bottom, 0, ch);
        double w = Math.Max(0, right - x);
        double h = Math.Max(0, bottom - y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = w;
        SelectionRect.Height = h;

        // Top dim bar
        Canvas.SetLeft(DimTop, 0);
        Canvas.SetTop(DimTop, 0);
        DimTop.Width = cw;
        DimTop.Height = y;

        // Bottom dim bar
        Canvas.SetLeft(DimBottom, 0);
        Canvas.SetTop(DimBottom, bottom);
        DimBottom.Width = cw;
        DimBottom.Height = Math.Max(0, ch - bottom);

        // Left dim bar
        Canvas.SetLeft(DimLeft, 0);
        Canvas.SetTop(DimLeft, y);
        DimLeft.Width = x;
        DimLeft.Height = h;

        // Right dim bar
        Canvas.SetLeft(DimRight, right);
        Canvas.SetTop(DimRight, y);
        DimRight.Width = Math.Max(0, cw - right);
        DimRight.Height = h;

        int pxW = (int)Math.Round(w * (_frozenBitmap.Width / cw));
        int pxH = (int)Math.Round(h * (_frozenBitmap.Height / ch));
        SizeBadgeText.Text = $"{pxW} × {pxH}";

        double badgeX = x;
        double badgeY = y >= 32 ? y - 28 : Math.Min(ch - 28, bottom + 6);
        Canvas.SetLeft(SizeBadge, Math.Clamp(badgeX, 4, Math.Max(4, cw - 110)));
        Canvas.SetTop(SizeBadge, Math.Max(4, badgeY));
    }

    private static Rect MakeNormalizedRect(System.Windows.Point a, System.Windows.Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double w = Math.Abs(b.X - a.X);
        double h = Math.Abs(b.Y - a.Y);
        return new Rect(x, y, w, h);
    }

    private static BitmapSource ToBitmapSource(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }
}
