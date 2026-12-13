using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Gnisten.Widgets;

/// <summary>
/// Full-screen colour picker. Takes a still picture of all screens, shows it over everything with a
/// magnifier at the pointer, and reports the colour of the pixel you click. Esc or right-click cancels.
/// </summary>
public sealed class ColorPickerOverlay : Window
{
    public event Action<Color>? Picked;

    private const int Zoom = 9, Span = 13; // magnifier: 13×13 pixels, 9× bigger
    private readonly int _left, _top, _width, _height;
    private readonly int[] _pixels;
    private readonly BitmapSource _shot;
    private readonly Canvas _canvas = new();
    private readonly Border _loupe;
    private readonly Image _zoomed;
    private readonly Border _swatch;
    private readonly TextBlock _hex;
    private Color _color;

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    public ColorPickerOverlay()
    {
        // The whole desktop across all monitors, in real pixels.
        _left = GetSystemMetrics(76); _top = GetSystemMetrics(77);
        _width = GetSystemMetrics(78); _height = GetSystemMetrics(79);

        using (var bitmap = new System.Drawing.Bitmap(_width, _height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        {
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
                g.CopyFromScreen(_left, _top, 0, 0, bitmap.Size);
            var hbitmap = bitmap.GetHbitmap();
            try { _shot = Imaging.CreateBitmapSourceFromHBitmap(hbitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
            finally { DeleteObject(hbitmap); }
        }
        var bgr = new FormatConvertedBitmap(_shot, PixelFormats.Bgr32, null, 0);
        _pixels = new int[_width * _height];
        bgr.CopyPixels(_pixels, _width * 4, 0);
        _shot.Freeze();

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        Title = "Pick a colour";

        var screen = new Image { Source = _shot, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(screen, BitmapScalingMode.NearestNeighbor);
        var grid = new Grid();
        grid.Children.Add(screen);
        grid.Children.Add(_canvas);
        Content = grid;

        // Magnifier: zoomed pixels with the picked one outlined, and the colour below.
        _zoomed = new Image { Width = Zoom * Span, Height = Zoom * Span, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_zoomed, BitmapScalingMode.NearestNeighbor);
        var centre = new Rectangle { Width = Zoom + 2, Height = Zoom + 2, Stroke = Brushes.White, StrokeThickness = 1.5,
                                     HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var zoomBox = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true,
                                   Child = new Grid { Children = { _zoomed, centre } } };
        zoomBox.Clip = new RectangleGeometry(new Rect(0, 0, Zoom * Span, Zoom * Span), 10, 10);
        _swatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1) };
        _hex = new TextBlock { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var label = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 7, 0, 1), Children = { _swatch, _hex } };
        _loupe = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(6),
            IsHitTestVisible = false,
            Child = new StackPanel { Children = { zoomBox, label } },
        };
        _canvas.Children.Add(_loupe);

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, new IntPtr(-1), _left, _top, _width, _height, 0x0040); // topmost, exact pixels
        };
        Loaded += (_, _) => { Activate(); Keyboard.Focus(this); Follow(); };
        MouseMove += (_, _) => Follow();
        MouseLeftButtonUp += (_, _) => { Picked?.Invoke(_color); Close(); };
        MouseRightButtonUp += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Deactivated += (_, _) => { if (IsVisible) Close(); };
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    private void Follow()
    {
        var screen = Native.CursorPosition();
        int x = Math.Clamp((int)screen.X - _left, 0, _width - 1), y = Math.Clamp((int)screen.Y - _top, 0, _height - 1);
        int bgr = _pixels[y * _width + x];
        _color = Color.FromRgb((byte)(bgr >> 16), (byte)(bgr >> 8), (byte)bgr);
        _swatch.Background = new SolidColorBrush(_color);
        _hex.Text = ColorWidget.Hex(_color);

        int half = Span / 2;
        int cx = Math.Clamp(x - half, 0, _width - Span), cy = Math.Clamp(y - half, 0, _height - Span);
        _zoomed.Source = new CroppedBitmap(_shot, new Int32Rect(cx, cy, Span, Span));

        // Place the magnifier beside the pointer, flipped near the screen edges.
        var p = PointFromScreen(screen);
        _loupe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _loupe.DesiredSize;
        double left = p.X + 22 + size.Width > ActualWidth ? p.X - 22 - size.Width : p.X + 22;
        double top = p.Y + 22 + size.Height > ActualHeight ? p.Y - 22 - size.Height : p.Y + 22;
        Canvas.SetLeft(_loupe, left);
        Canvas.SetTop(_loupe, top);
    }
}
