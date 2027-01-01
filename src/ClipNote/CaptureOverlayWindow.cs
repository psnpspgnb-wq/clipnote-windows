using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace ClipNote.App;

/// <summary>Fullscreen frozen-frame overlay for range capture.
/// The screenshot is taken before the overlay appears, so the overlay
/// itself is never captured and multi-monitor coordinates stay consistent.</summary>
internal sealed class CaptureOverlayWindow : Window
{
    private readonly Drawing.Bitmap _frozen;
    private readonly Drawing.Rectangle _virtualBounds;
    private readonly Canvas _canvas;
    private readonly Border _selection;
    private readonly TextBlock _hint;
    private Point? _start;

    /// <summary>Raised with PNG bytes of the selected region.</summary>
    public event Action<byte[]>? Captured;

    public CaptureOverlayWindow(Drawing.Bitmap frozen, Drawing.Rectangle virtualBounds)
    {
        _frozen = frozen;
        _virtualBounds = virtualBounds;
        Title = "ClipNote 範囲キャプチャ";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _canvas = new Canvas();
        var image = new Image
        {
            Source = ToBitmapSource(frozen),
            Stretch = Stretch.Fill,
            Opacity = 0.85,
        };
        _canvas.Children.Add(image);
        image.Width = Width;
        image.Height = Height;

        _selection = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF)),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0x4C, 0xC2, 0xFF)),
            Visibility = Visibility.Collapsed,
        };
        _canvas.Children.Add(_selection);

        _hint = new TextBlock
        {
            Text = "ドラッグで範囲選択 / Escで取消",
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(0xAA, 0, 0, 0)),
            Padding = new Thickness(10, 5, 10, 5),
            FontFamily = Theme.UiFont,
            FontSize = 13,
        };
        Canvas.SetLeft(_hint, 16);
        Canvas.SetTop(_hint, 16);
        _canvas.Children.Add(_hint);

        Content = _canvas;
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        Closed += (_, _) => _frozen.Dispose();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(_canvas);
        _selection.Visibility = Visibility.Visible;
        UpdateSelection(_start.Value);
        CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_start is null) return;
        UpdateSelection(e.GetPosition(_canvas));
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_start is null) return;
        var end = e.GetPosition(_canvas);
        var rect = Normalize(_start.Value, end);
        _start = null;
        ReleaseMouseCapture();
        Close();
        if (rect.Width < 8 || rect.Height < 8) return;

        // Map overlay (WPF) coordinates to frozen bitmap pixels proportionally.
        var scaleX = _frozen.Width / Math.Max(1, ActualWidth);
        var scaleY = _frozen.Height / Math.Max(1, ActualHeight);
        var crop = new Drawing.Rectangle(
            Math.Clamp((int)(rect.X * scaleX), 0, _frozen.Width - 1),
            Math.Clamp((int)(rect.Y * scaleY), 0, _frozen.Height - 1),
            Math.Clamp((int)(rect.Width * scaleX), 1, _frozen.Width),
            Math.Clamp((int)(rect.Height * scaleY), 1, _frozen.Height));
        if (crop.Right > _frozen.Width) crop.Width = _frozen.Width - crop.X;
        if (crop.Bottom > _frozen.Height) crop.Height = _frozen.Height - crop.Y;

        using var cropped = _frozen.Clone(crop, DrawingImaging.PixelFormat.Format32bppArgb);
        using var ms = new MemoryStream();
        cropped.Save(ms, DrawingImaging.ImageFormat.Png);
        Captured?.Invoke(ms.ToArray());
    }

    private void UpdateSelection(Point current)
    {
        if (_start is null) return;
        var rect = Normalize(_start.Value, current);
        Canvas.SetLeft(_selection, rect.X);
        Canvas.SetTop(_selection, rect.Y);
        _selection.Width = rect.Width;
        _selection.Height = rect.Height;
        _hint.Text = $"{(int)rect.Width} x {(int)rect.Height}  Escで取消";
    }

    private static Rect Normalize(Point a, Point b) => new(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    internal static BitmapSource ToBitmapSource(Drawing.Bitmap bitmap)
    {
        var handle = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
