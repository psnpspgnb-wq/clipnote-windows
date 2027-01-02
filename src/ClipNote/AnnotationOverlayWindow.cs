using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ClipNote.Core;

namespace ClipNote.App;

/// <summary>
/// Temporary presentation annotation overlay (REQUIREMENTS F18).
/// References: Microsoft ZoomIt (color keys, Ctrl+Z undo, E clear,
/// Esc/right-click exit), gInk/ppInk (minimal UI, pointer vs drawing
/// separation, spotlight). Unlike PowerPoint's built-in pen/laser
/// (slideshow only), this works over any app and screen share.
///
/// Laser/spotlight modes are click-through (WS_EX_TRANSPARENT) so slide
/// advance clicks reach the app behind; the toolbar is a separate
/// no-activate window so it stays clickable in those modes. Annotations
/// are never saved and never touch the clipboard or history; closing
/// discards everything. The overlay is created on demand and destroyed
/// on close so it does not sit in resident memory.
/// </summary>
internal sealed class AnnotationOverlayWindow : Window
{
    private readonly AnnotationState _state = new();
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    private readonly List<UIElement> _strokes = new();
    private readonly IntPtr _targetWindow;
    private readonly AnnotationToolbarWindow _toolbar;
    private readonly DispatcherTimer _cursorTimer;
    private readonly Ellipse _laserDot;
    private readonly System.Windows.Shapes.Path _spotlightDim;
    private readonly Ellipse _spotlightRing;

    private UIElement? _current;
    private Polyline? _currentLine;
    private Shape? _currentShape;
    private Line? _arrowLine;
    private Polygon? _arrowHead;
    private Point _start;
    private bool _drawing;
    private bool _forwarding;
    private bool _closing;

    public AnnotationOverlayWindow(IntPtr targetWindow)
    {
        _targetWindow = targetWindow;
        Title = "ClipNote プレゼン注釈";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        FontFamily = Theme.UiFont;

        _spotlightDim = new System.Windows.Shapes.Path
        {
            Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _spotlightRing = new Ellipse
        {
            Width = AnnotationPalette.SpotlightRadius * 2,
            Height = AnnotationPalette.SpotlightRadius * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _laserDot = new Ellipse
        {
            Width = 20,
            Height = 20,
            Stroke = Brushes.White,
            StrokeThickness = 2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _canvas.Children.Add(_spotlightDim);
        _canvas.Children.Add(_spotlightRing);
        _canvas.Children.Add(_laserDot);
        Content = _canvas;

        _toolbar = new AnnotationToolbarWindow(this);

        // In click-through modes the window receives no mouse moves, so
        // the laser dot / spotlight follow the system cursor by polling.
        // The timer exists only while the overlay is open.
        _cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _cursorTimer.Tick += (_, _) => UpdatePointerVisuals();

        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonDown += (_, _) => Close(); // ZoomIt style
        KeyDown += OnKeyDown;
        SourceInitialized += (_, _) => ApplyMode();
        Closed += OnClosed;
    }

    public void ShowOverlay()
    {
        Show();
        _toolbar.Show();
        Activate();
        Focus();
        _cursorTimer.Start();
        UpdatePointerVisuals();
        _toolbar.Refresh(_state);
    }

    // ---------- mode / click-through ----------
    private void ApplyMode()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        style |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED;
        if (_state.IsClickThrough)
            style |= NativeMethods.WS_EX_TRANSPARENT;
        else
            style &= ~NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)style);
        Cursor = _state.Tool == AnnotationTool.Laser ? Cursors.None : Cursors.Cross;
        _laserDot.Visibility = _state.Tool == AnnotationTool.Laser
            ? Visibility.Visible : Visibility.Collapsed;
        var spot = _state.Tool == AnnotationTool.Spotlight
            ? Visibility.Visible : Visibility.Collapsed;
        _spotlightDim.Visibility = spot;
        _spotlightRing.Visibility = spot;
        UpdatePointerVisuals();
    }

    private Point CursorInCanvas()
    {
        if (!NativeMethods.GetCursorPos(out var point))
            return new Point(Width / 2, Height / 2);
        try
        {
            return _canvas.PointFromScreen(new Point(point.X, point.Y));
        }
        catch
        {
            return new Point(point.X - Left, point.Y - Top);
        }
    }

    private void UpdatePointerVisuals()
    {
        if (_state.Tool is not (AnnotationTool.Laser or AnnotationTool.Spotlight))
            return;
        var pos = CursorInCanvas();
        if (_state.Tool == AnnotationTool.Laser)
        {
            _laserDot.Fill = BrushFor(_state.Color, 0xDD);
            Canvas.SetLeft(_laserDot, pos.X - _laserDot.Width / 2);
            Canvas.SetTop(_laserDot, pos.Y - _laserDot.Height / 2);
        }
        else
        {
            var r = AnnotationPalette.SpotlightRadius;
            var full = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
            var hole = new EllipseGeometry(pos, r, r);
            _spotlightDim.Data = new CombinedGeometry(
                GeometryCombineMode.Exclude, full, hole);
            Canvas.SetLeft(_spotlightRing, pos.X - r);
            Canvas.SetTop(_spotlightRing, pos.Y - r);
        }
    }

    // ---------- tool selection (toolbar + keyboard) ----------
    internal void SelectTool(AnnotationTool tool)
    {
        CancelCurrentStroke();
        _state.SelectTool(tool);
        ApplyMode();
        _toolbar.Refresh(_state);
        if (_state.IsDrawing)
        {
            Activate();
            Focus();
        }
    }

    internal void SelectColor(int index)
    {
        _state.SelectColor(index);
        _toolbar.Refresh(_state);
        UpdatePointerVisuals();
    }

    internal void CycleWidth()
    {
        _state.CycleWidth(1);
        _toolbar.Refresh(_state);
    }

    internal void Undo()
    {
        if (!_state.UndoStroke() || _strokes.Count == 0) return;
        var last = _strokes[^1];
        _strokes.RemoveAt(_strokes.Count - 1);
        _canvas.Children.Remove(last);
    }

    internal void ClearAll()
    {
        foreach (var stroke in _strokes) _canvas.Children.Remove(stroke);
        _strokes.Clear();
        _state.ClearStrokes();
    }

    // ---------- drawing ----------
    private static SolidColorBrush BrushFor(AnnotationColor color, byte alpha) =>
        new(Color.FromArgb(alpha,
            (byte)(color.Argb >> 16), (byte)(color.Argb >> 8), (byte)color.Argb));

    private SolidColorBrush CurrentBrush() =>
        BrushFor(_state.Color, _state.EffectiveAlpha);

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_state.IsClickThrough || _drawing) return;
        _start = e.GetPosition(_canvas);
        _drawing = true;
        CaptureMouse();
        var brush = CurrentBrush();
        var width = _state.EffectiveWidth;
        switch (_state.Tool)
        {
            case AnnotationTool.Pen:
            case AnnotationTool.Highlighter:
                _currentLine = new Polyline
                {
                    Stroke = brush,
                    StrokeThickness = width,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                };
                _currentLine.Points.Add(_start);
                _current = _currentLine;
                break;
            case AnnotationTool.Rectangle:
                _currentShape = new Rectangle
                {
                    Stroke = brush, StrokeThickness = width, IsHitTestVisible = false,
                };
                _current = _currentShape;
                break;
            case AnnotationTool.Ellipse:
                _currentShape = new Ellipse
                {
                    Stroke = brush, StrokeThickness = width, IsHitTestVisible = false,
                };
                _current = _currentShape;
                break;
            case AnnotationTool.Arrow:
                var group = new Canvas { IsHitTestVisible = false };
                _arrowLine = new Line
                {
                    X1 = _start.X, Y1 = _start.Y, X2 = _start.X, Y2 = _start.Y,
                    Stroke = brush, StrokeThickness = width,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                };
                _arrowHead = new Polygon { Fill = brush };
                group.Children.Add(_arrowLine);
                group.Children.Add(_arrowHead);
                _current = group;
                break;
        }
        if (_current is not null) _canvas.Children.Add(_current);
        // Keep the laser dot / spotlight above strokes.
        _canvas.Children.Remove(_laserDot);
        _canvas.Children.Add(_laserDot);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_drawing || _current is null) return;
        var pos = e.GetPosition(_canvas);
        switch (_state.Tool)
        {
            case AnnotationTool.Pen:
            case AnnotationTool.Highlighter:
                if (_currentLine is null) return;
                if (_currentLine.Points.Count >= AnnotationPalette.MaxPointsPerStroke)
                    return;
                var last = _currentLine.Points[^1];
                if (AnnotationGeometry.ShouldKeepPoint(last.X, last.Y, pos.X, pos.Y))
                    _currentLine.Points.Add(pos);
                break;
            case AnnotationTool.Rectangle:
            case AnnotationTool.Ellipse:
                if (_currentShape is null) return;
                Canvas.SetLeft(_currentShape, Math.Min(_start.X, pos.X));
                Canvas.SetTop(_currentShape, Math.Min(_start.Y, pos.Y));
                _currentShape.Width = Math.Abs(pos.X - _start.X);
                _currentShape.Height = Math.Abs(pos.Y - _start.Y);
                break;
            case AnnotationTool.Arrow:
                if (_arrowLine is null || _arrowHead is null) return;
                _arrowLine.X2 = pos.X;
                _arrowLine.Y2 = pos.Y;
                var head = AnnotationGeometry.ArrowHead(
                    _start.X, _start.Y, pos.X, pos.Y, _state.Width);
                _arrowHead.Points = new PointCollection
                {
                    new(pos.X, pos.Y), new(head.X1, head.Y1), new(head.X2, head.Y2),
                };
                break;
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawing) return;
        _drawing = false;
        ReleaseMouseCapture();
        if (_current is null) return;
        // A click without drag on shape tools leaves a dot-sized shape;
        // keep it only for pen/highlighter.
        var tiny = _state.Tool is AnnotationTool.Rectangle or AnnotationTool.Ellipse
            && (_currentShape is null || _currentShape.Width < 4 || _currentShape.Height < 4);
        if (tiny)
        {
            _canvas.Children.Remove(_current);
        }
        else
        {
            _strokes.Add(_current);
            if (_state.AddStroke() && _strokes.Count > 1)
            {
                var oldest = _strokes[0];
                _strokes.RemoveAt(0);
                _canvas.Children.Remove(oldest);
            }
        }
        _current = null;
        _currentLine = null;
        _currentShape = null;
        _arrowLine = null;
        _arrowHead = null;
    }

    private void CancelCurrentStroke()
    {
        if (_current is not null) _canvas.Children.Remove(_current);
        _current = null;
        _currentLine = null;
        _currentShape = null;
        _arrowLine = null;
        _arrowHead = null;
        _drawing = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    // ---------- keyboard ----------
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                return;
            case Key.Z when ctrl:
                Undo();
                e.Handled = true;
                return;
            case Key.E when !ctrl:
                ClearAll();
                e.Handled = true;
                return;
            case Key.T when !ctrl:
                CycleWidth();
                e.Handled = true;
                return;
            case Key.OemPlus:
            case Key.Add:
                _state.CycleWidth(1);
                _toolbar.Refresh(_state);
                e.Handled = true;
                return;
            case Key.OemMinus:
            case Key.Subtract:
                _state.CycleWidth(-1);
                _toolbar.Refresh(_state);
                e.Handled = true;
                return;
            // Slide-advance keys are forwarded to the app behind.
            case Key.PageDown: ForwardKey(0x22); e.Handled = true; return;
            case Key.PageUp: ForwardKey(0x21); e.Handled = true; return;
            case Key.Space: ForwardKey(0x20); e.Handled = true; return;
            case Key.Right: ForwardKey(0x27); e.Handled = true; return;
            case Key.Left: ForwardKey(0x25); e.Handled = true; return;
            case Key.Down: ForwardKey(0x28); e.Handled = true; return;
            case Key.Up: ForwardKey(0x26); e.Handled = true; return;
        }
        if (e.Key >= Key.D1 && e.Key <= Key.D7 && !ctrl)
        {
            if (_state.SelectToolByDigit(e.Key - Key.D1 + 1))
            {
                CancelCurrentStroke();
                ApplyMode();
                _toolbar.Refresh(_state);
            }
            e.Handled = true;
            return;
        }
        // ZoomIt color keys (Shift+color = highlighter).
        var letter = e.Key.ToString();
        if (!ctrl && letter.Length == 1 &&
            _state.SelectColorByKey(letter[0], shift))
        {
            ApplyMode();
            _toolbar.Refresh(_state);
            e.Handled = true;
        }
    }

    /// <summary>Best-effort slide-advance forwarding in drawing modes:
    /// briefly focus the previous app, send the key, then take focus
    /// back. In laser/spotlight modes keys already reach that app
    /// because the overlay is click-through and unfocused after a click.
    /// Unverified on real PowerPoint; see docs/COMPATIBILITY.md.</summary>
    private async void ForwardKey(ushort virtualKey)
    {
        if (_forwarding || _closing) return;
        if (_targetWindow == IntPtr.Zero || !NativeMethods.IsWindow(_targetWindow))
            return;
        _forwarding = true;
        try
        {
            NativeMethods.SetForegroundWindow(_targetWindow);
            await Task.Delay(60);
            NativeMethods.SendKey(virtualKey);
            await Task.Delay(40);
            if (!_closing && IsVisible)
            {
                Activate();
                Focus();
            }
        }
        catch
        {
            // forwarding is best-effort
        }
        finally
        {
            _forwarding = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _cursorTimer.Stop();
        CancelCurrentStroke();
        ClearAll();
        _toolbar.Close();
    }
}

/// <summary>Small floating toolbar for the annotation overlay. Separate
/// no-activate window so it stays clickable while the overlay itself is
/// click-through (laser/spotlight), without stealing focus from the
/// presentation app.</summary>
internal sealed class AnnotationToolbarWindow : Window
{
    private readonly AnnotationOverlayWindow _overlay;
    private readonly List<Button> _toolButtons = new();
    private readonly List<Button> _colorButtons = new();
    private readonly Button _widthButton;

    private static readonly string[] ToolLabels =
        { "1 レーザー", "2 ペン", "3 蛍光", "4 枠", "5 楕円", "6 矢印", "7 スポット" };
    private static readonly string[] WidthLabels = { "細", "中", "太" };

    public AnnotationToolbarWindow(AnnotationOverlayWindow overlay)
    {
        _overlay = overlay;
        Title = "ClipNote 注釈ツールバー";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = Theme.UiFont;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < ToolLabels.Length; i++)
        {
            var tool = (AnnotationTool)i;
            var button = MakeButton(ToolLabels[i]);
            button.Click += (_, _) => _overlay.SelectTool(tool);
            _toolButtons.Add(button);
            row.Children.Add(button);
        }
        row.Children.Add(Separator());
        for (var i = 0; i < AnnotationPalette.Colors.Count; i++)
        {
            var index = i;
            var color = AnnotationPalette.Colors[i];
            var dot = new Ellipse
            {
                Width = 16,
                Height = 16,
                Fill = new SolidColorBrush(Color.FromArgb(0xFF,
                    (byte)(color.Argb >> 16), (byte)(color.Argb >> 8), (byte)color.Argb)),
                Stroke = Brushes.White,
                StrokeThickness = 1,
            };
            var button = MakeButton(null);
            button.Content = dot;
            button.ToolTip = $"{color.Name} ({color.Key})";
            button.Click += (_, _) => _overlay.SelectColor(index);
            _colorButtons.Add(button);
            row.Children.Add(button);
        }
        row.Children.Add(Separator());
        _widthButton = MakeButton("太さ:中");
        _widthButton.Click += (_, _) => _overlay.CycleWidth();
        row.Children.Add(_widthButton);
        var undo = MakeButton("戻す");
        undo.Click += (_, _) => _overlay.Undo();
        row.Children.Add(undo);
        var clear = MakeButton("全消し");
        clear.Click += (_, _) => _overlay.ClearAll();
        row.Children.Add(clear);
        var close = MakeButton("✕ 終了");
        close.Click += (_, _) => _overlay.Close();
        row.Children.Add(close);

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x20, 0x20, 0x20)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 6, 8, 6),
            Child = row,
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            style |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)style);
        };
        Loaded += (_, _) =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Left + (work.Width - ActualWidth) / 2;
            Top = work.Bottom - ActualHeight - 16;
        };
    }

    private static Border Separator() => new()
    {
        Width = 1,
        Margin = new Thickness(6, 4, 6, 4),
        Background = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
    };

    private static Button MakeButton(string? text) => new()
    {
        Content = text,
        Focusable = false,
        Foreground = Brushes.White,
        Background = Brushes.Transparent,
        BorderBrush = Brushes.Transparent,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 5, 8, 5),
        Margin = new Thickness(1, 0, 1, 0),
        FontFamily = Theme.UiFont,
        FontSize = 12,
        Cursor = Cursors.Hand,
    };

    internal void Refresh(AnnotationState state)
    {
        for (var i = 0; i < _toolButtons.Count; i++)
        {
            var selected = (int)state.Tool == i;
            _toolButtons[i].Background = selected
                ? new SolidColorBrush(Color.FromArgb(0xFF, 0x00, 0x67, 0xC0))
                : Brushes.Transparent;
        }
        for (var i = 0; i < _colorButtons.Count; i++)
        {
            _colorButtons[i].BorderBrush = state.ColorIndex == i
                ? Brushes.White : Brushes.Transparent;
        }
        _widthButton.Content = "太さ:" + WidthLabels[state.WidthIndex];
    }
}
