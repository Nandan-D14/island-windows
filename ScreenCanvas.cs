using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Island;

enum CanvasTool { Pen, Highlighter, Arrow, Rect, Eraser }
enum CanvasAuthor { User, Gemini }

sealed record CanvasItem(UIElement Element, CanvasAuthor Author);

// Full-screen transparent overlay where Gemini draws animated vector annotations
// and the user can sketch directly over any app.
// Deliberately NOT excluded from screen capture so ScreenGrab.Jpeg() captures
// the underlying screen + drawings composited together.
sealed class CanvasOverlayWindow : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;

    readonly Grid _root = new() { Background = Brushes.Transparent };
    readonly Canvas _layer = new() { ClipToBounds = true };
    readonly Border _drawFrame = new()
    {
        BorderThickness = new Thickness(2.5),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, 0x0A, 0x84, 0xFF)),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed
    };

    readonly List<CanvasItem> _items = [];
    IntPtr _hwnd;
    bool _drawMode;
    bool _dimBackdrop;

    // active user stroke state
    bool _drawing;
    Point _startPt;
    Polyline? _activePoly;
    UIElement? _activeShape;

    public CanvasTool Tool { get; set; } = CanvasTool.Pen;
    public Color StrokeColor { get; set; } = Color.FromRgb(0xFF, 0x45, 0x3A);
    public bool IsDrawMode => _drawMode;
    public bool DimBackdrop => _dimBackdrop;
    public bool HasUserInk => _items.Any(i => i.Author == CanvasAuthor.User);
    public bool HasAnyInk => _items.Count > 0;

    public event Action? StrokeCompleted;
    public event Action? EscapePressed;
    public event Action? ContentChanged;

    public CanvasOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        _root.Children.Add(_layer);
        _root.Children.Add(_drawFrame);
        Content = _root;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyWindowMode();
        };

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        KeyDown += OnKey;
    }

    public void SetDrawMode(bool draw)
    {
        _drawMode = draw;
        ApplyWindowMode();
        if (draw)
        {
            Cursor = Tool == CanvasTool.Eraser ? Cursors.Cross : Cursors.Pen;
            Activate();
        }
        else
        {
            Cursor = Cursors.Arrow;
            CancelActiveStroke();
        }
    }

    public void SetDimBackdrop(bool dim)
    {
        _dimBackdrop = dim;
        ApplyBackdrop();
    }

    void ApplyWindowMode()
    {
        if (_hwnd != IntPtr.Zero)
        {
            int ex = GetWindowLong(_hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW;
            if (_drawMode) ex &= ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
            else ex |= WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
            SetWindowLong(_hwnd, GWL_EXSTYLE, ex);
        }
        _drawFrame.Visibility = _drawMode ? Visibility.Visible : Visibility.Collapsed;
        ApplyBackdrop();
    }

    void ApplyBackdrop()
    {
        if (_dimBackdrop)
            _root.Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x0B, 0x0C, 0x10));
        else if (_drawMode)
            _root.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // invisible but hit-testable
        else
            _root.Background = Brushes.Transparent;
    }

    // ================= User drawing =================
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            EscapePressed?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            UndoLast(CanvasAuthor.User);
            e.Handled = true;
        }
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (!_drawMode) return;
        _startPt = e.GetPosition(_layer);
        _drawing = true;
        CaptureMouse();

        if (Tool == CanvasTool.Eraser)
        {
            EraseAt(_startPt);
            return;
        }

        if (Tool is CanvasTool.Pen or CanvasTool.Highlighter)
        {
            bool hi = Tool == CanvasTool.Highlighter;
            var poly = new Polyline
            {
                Stroke = new SolidColorBrush(StrokeColor),
                StrokeThickness = hi ? 18 : 3.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Opacity = hi ? 0.42 : 0.96,
                IsHitTestVisible = false,
                Effect = hi ? null : MakeHalo()
            };
            poly.Points.Add(_startPt);
            _activePoly = poly;
            _layer.Children.Add(poly);
        }
        else if (Tool == CanvasTool.Arrow)
        {
            _activeShape = BuildArrowElement(_startPt, _startPt, StrokeColor, 3.5, null);
            _layer.Children.Add(_activeShape);
        }
        else if (Tool == CanvasTool.Rect)
        {
            _activeShape = BuildRectElement(_startPt.X, _startPt.Y, 1, 1, StrokeColor, true, 3, null);
            _layer.Children.Add(_activeShape);
        }
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (!_drawing || !_drawMode) return;
        var pt = e.GetPosition(_layer);

        if (Tool == CanvasTool.Eraser)
        {
            EraseAt(pt);
            return;
        }

        if (_activePoly != null)
        {
            if (_activePoly.Points.Count == 0 || (_activePoly.Points[^1] - pt).Length >= 2.0)
                _activePoly.Points.Add(pt);
        }
        else if (Tool == CanvasTool.Arrow && _activeShape != null)
        {
            _layer.Children.Remove(_activeShape);
            _activeShape = BuildArrowElement(_startPt, pt, StrokeColor, 3.5, null);
            _layer.Children.Add(_activeShape);
        }
        else if (Tool == CanvasTool.Rect && _activeShape != null)
        {
            _layer.Children.Remove(_activeShape);
            double x = Math.Min(_startPt.X, pt.X), y = Math.Min(_startPt.Y, pt.Y);
            double w = Math.Max(2, Math.Abs(pt.X - _startPt.X)), h = Math.Max(2, Math.Abs(pt.Y - _startPt.Y));
            _activeShape = BuildRectElement(x, y, w, h, StrokeColor, true, 3, null);
            _layer.Children.Add(_activeShape);
        }
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawing) return;
        _drawing = false;
        ReleaseMouseCapture();

        if (Tool == CanvasTool.Eraser)
        {
            StrokeCompleted?.Invoke();
            return;
        }

        UIElement? finished = null;
        if (_activePoly != null)
        {
            if (_activePoly.Points.Count == 1)
            {
                var p = _activePoly.Points[0];
                _activePoly.Points.Add(new Point(p.X + 0.5, p.Y + 0.5));
            }
            finished = _activePoly;
            _activePoly = null;
        }
        else if (_activeShape != null)
        {
            finished = _activeShape;
            _activeShape = null;
        }

        if (finished != null)
        {
            _items.Add(new CanvasItem(finished, CanvasAuthor.User));
            ContentChanged?.Invoke();
            StrokeCompleted?.Invoke();
        }
    }

    void CancelActiveStroke()
    {
        if (!_drawing) return;
        _drawing = false;
        ReleaseMouseCapture();
        if (_activePoly != null) { _layer.Children.Remove(_activePoly); _activePoly = null; }
        if (_activeShape != null) { _layer.Children.Remove(_activeShape); _activeShape = null; }
    }

    void EraseAt(Point pt)
    {
        var hitRect = new Rect(pt.X - 18, pt.Y - 18, 36, 36);
        bool removed = false;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var el = _items[i].Element;
            if (ElementIntersects(el, hitRect))
            {
                _layer.Children.Remove(el);
                _items.RemoveAt(i);
                removed = true;
            }
        }
        if (removed) ContentChanged?.Invoke();
    }

    bool ElementIntersects(UIElement el, Rect hit)
    {
        if (el is Polyline pl)
            return pl.Points.Any(hit.Contains);
        if (el is FrameworkElement fe)
        {
            double l = Canvas.GetLeft(fe), t = Canvas.GetTop(fe);
            if (double.IsNaN(l)) l = 0;
            if (double.IsNaN(t)) t = 0;
            double w = fe.ActualWidth > 0 ? fe.ActualWidth : fe.Width;
            double h = fe.ActualHeight > 0 ? fe.ActualHeight : fe.Height;
            if (double.IsNaN(w) || w <= 0) w = 40;
            if (double.IsNaN(h) || h <= 0) h = 40;
            return hit.IntersectsWith(new Rect(l, t, w, h));
        }
        return false;
    }

    // ================= Undo / Clear =================
    public bool UndoLast(CanvasAuthor? author = null)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            if (author == null || _items[i].Author == author)
            {
                _layer.Children.Remove(_items[i].Element);
                _items.RemoveAt(i);
                ContentChanged?.Invoke();
                return true;
            }
        }
        return false;
    }

    public void RemoveBatch(List<CanvasItem> batch)
    {
        bool any = false;
        foreach (var item in batch)
        {
            if (_items.Remove(item))
            {
                _layer.Children.Remove(item.Element);
                any = true;
            }
        }
        if (any) ContentChanged?.Invoke();
    }

    public int Clear(string who = "all")
    {
        int n = 0;
        var w = who.Trim().ToLowerInvariant();
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            bool match = w switch
            {
                "gemini" => _items[i].Author == CanvasAuthor.Gemini,
                "user" => _items[i].Author == CanvasAuthor.User,
                _ => true
            };
            if (match)
            {
                _layer.Children.Remove(_items[i].Element);
                _items.RemoveAt(i);
                n++;
            }
        }
        if (n > 0) ContentChanged?.Invoke();
        return n;
    }

    // ================= Gemini vector renderer (0..1000 normalized coords) =================
    double Px(double nx) => Math.Clamp(nx, 0, 1000) / 1000.0 * (ActualWidth > 0 ? ActualWidth : Width);
    double Py(double ny) => Math.Clamp(ny, 0, 1000) / 1000.0 * (ActualHeight > 0 ? ActualHeight : Height);
    double Ps(double nr) => Math.Clamp(nr, 0, 1000) / 1000.0 * Math.Min(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);

    public List<CanvasItem> DrawGeminiElements(JsonArray elements, bool clearFirst, double fadeSeconds)
    {
        if (clearFirst) Clear("gemini");
        var batch = new List<CanvasItem>();

        foreach (var node in elements)
        {
            if (node is not JsonObject o) continue;
            var el = RenderGeminiPrimitive(o);
            if (el == null) continue;
            el.Opacity = 0;
            _layer.Children.Add(el);
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            var item = new CanvasItem(el, CanvasAuthor.Gemini);
            _items.Add(item);
            batch.Add(item);
        }

        if (batch.Count > 0) ContentChanged?.Invoke();

        if (fadeSeconds > 0 && batch.Count > 0)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(fadeSeconds, 1, 120)) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                foreach (var item in batch)
                {
                    var anim = new DoubleAnimation(item.Element.Opacity, 0, TimeSpan.FromMilliseconds(400));
                    anim.Completed += (_, _) =>
                    {
                        if (_items.Remove(item)) _layer.Children.Remove(item.Element);
                        ContentChanged?.Invoke();
                    };
                    item.Element.BeginAnimation(OpacityProperty, anim);
                }
            };
            t.Start();
        }
        return batch;
    }

    UIElement? RenderGeminiPrimitive(JsonObject o)
    {
        static double D(JsonObject obj, string k, double def = 0) =>
            obj[k] != null && double.TryParse(obj[k]!.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : def;
        static string S(JsonObject obj, string k, string def = "") => obj[k]?.ToString() ?? def;
        static bool B(JsonObject obj, string k, bool def = false) =>
            obj[k] != null && bool.TryParse(obj[k]!.ToString(), out var b) ? b : def;

        var type = S(o, "type").Trim().ToLowerInvariant();
        var color = ParseColor(S(o, "color"), Color.FromRgb(0x32, 0xAD, 0xE6));
        double stroke = Math.Clamp(D(o, "stroke", 3.5), 1.5, 16);
        string? label = S(o, "label").Trim();
        if (label == "") label = null;

        switch (type)
        {
            case "arrow":
                return BuildArrowElement(new Point(Px(D(o, "x1")), Py(D(o, "y1"))),
                                         new Point(Px(D(o, "x2")), Py(D(o, "y2"))),
                                         color, stroke, label);

            case "line":
            {
                var line = new Line
                {
                    X1 = Px(D(o, "x1")), Y1 = Py(D(o, "y1")),
                    X2 = Px(D(o, "x2")), Y2 = Py(D(o, "y2")),
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = stroke,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                    Effect = MakeHalo()
                };
                if (B(o, "dashed")) line.StrokeDashArray = [6, 4];
                return line;
            }

            case "circle":
            case "ellipse":
            {
                double cx = Px(D(o, "x")), cy = Py(D(o, "y"));
                double rx = type == "circle" ? Ps(D(o, "r", 35)) : Px(D(o, "rx", 45));
                double ry = type == "circle" ? rx : Py(D(o, "ry", 30));
                bool fill = B(o, "fill", true);
                var g = new Canvas { IsHitTestVisible = false };
                var ell = new Ellipse
                {
                    Width = Math.Max(8, rx * 2),
                    Height = Math.Max(8, ry * 2),
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = stroke,
                    Fill = fill ? new SolidColorBrush(Color.FromArgb(0x22, color.R, color.G, color.B)) : Brushes.Transparent,
                    Effect = MakeHalo()
                };
                Canvas.SetLeft(ell, cx - rx);
                Canvas.SetTop(ell, cy - ry);
                g.Children.Add(ell);
                if (label != null)
                {
                    var pill = MakeLabelPill(label, color);
                    Canvas.SetLeft(pill, cx - rx);
                    Canvas.SetTop(pill, Math.Max(8, cy - ry - 32));
                    g.Children.Add(pill);
                }
                return g;
            }

            case "rect":
            case "box":
            case "highlight":
            {
                double x = Px(D(o, "x")), y = Py(D(o, "y"));
                double w = Math.Max(10, Px(D(o, "w", 120))), h = Math.Max(10, Py(D(o, "h", 50)));
                bool fill = B(o, "fill", true);
                return BuildRectElement(x, y, w, h, color, fill, stroke, label);
            }

            case "path":
            case "freehand":
            case "polyline":
            {
                if (o["points"] is not JsonArray pts || pts.Count < 2) return null;
                var pc = new PointCollection();
                foreach (var p in pts)
                {
                    if (p is JsonArray pair && pair.Count >= 2)
                    {
                        double.TryParse(pair[0]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var px);
                        double.TryParse(pair[1]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var py);
                        pc.Add(new Point(Px(px), Py(py)));
                    }
                    else if (p is JsonObject po)
                    {
                        pc.Add(new Point(Px(D(po, "x")), Py(D(po, "y"))));
                    }
                }
                if (pc.Count < 2) return null;
                bool closed = B(o, "closed");
                if (closed)
                {
                    return new Polygon
                    {
                        Points = pc,
                        Stroke = new SolidColorBrush(color),
                        StrokeThickness = stroke,
                        StrokeLineJoin = PenLineJoin.Round,
                        Fill = B(o, "fill") ? new SolidColorBrush(Color.FromArgb(0x28, color.R, color.G, color.B)) : Brushes.Transparent,
                        IsHitTestVisible = false,
                        Effect = MakeHalo()
                    };
                }
                return new Polyline
                {
                    Points = pc,
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = stroke,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    IsHitTestVisible = false,
                    Effect = MakeHalo()
                };
            }

            case "text":
            case "callout":
            {
                var txt = S(o, "text").Trim();
                if (txt == "") txt = label ?? "";
                if (txt == "") return null;
                double size = Math.Clamp(D(o, "size", 14), 11, 32);
                var pill = MakeLabelPill(txt, color, size);
                Canvas.SetLeft(pill, Px(D(o, "x")));
                Canvas.SetTop(pill, Py(D(o, "y")));
                return pill;
            }

            case "step":
            {
                int num = (int)Math.Max(1, Math.Round(D(o, "number", 1)));
                var txt = S(o, "text").Trim();
                if (txt == "" && label != null) txt = label;
                var row = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
                row.Children.Add(new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(color),
                    BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5),
                    Effect = MakeHalo(),
                    Child = new TextBlock
                    {
                        Text = num.ToString(), Foreground = Brushes.White, FontWeight = FontWeights.Bold,
                        FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                });
                if (txt != "")
                {
                    var pill = MakeLabelPill(txt, color, 13);
                    pill.Margin = new Thickness(6, 0, 0, 0);
                    row.Children.Add(pill);
                }
                Canvas.SetLeft(row, Px(D(o, "x")) - 14);
                Canvas.SetTop(row, Py(D(o, "y")) - 14);
                return row;
            }
        }
        return null;
    }

    static UIElement BuildArrowElement(Point from, Point to, Color color, double stroke, string? label)
    {
        var g = new Canvas { IsHitTestVisible = false };
        var brush = new SolidColorBrush(color);
        var line = new Line
        {
            X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y,
            Stroke = brush, StrokeThickness = stroke,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Effect = MakeHalo()
        };
        g.Children.Add(line);

        var v = to - from;
        if (v.Length > 6)
        {
            v.Normalize();
            var perp = new Vector(-v.Y, v.X);
            double headLen = Math.Clamp(stroke * 4.2, 12, 22);
            double headW = headLen * 0.55;
            var p1 = to - v * headLen + perp * headW;
            var p2 = to - v * headLen - perp * headW;
            g.Children.Add(new Polygon
            {
                Points = [to, p1, p2],
                Fill = brush,
                Effect = MakeHalo()
            });
        }

        if (label != null)
        {
            var pill = MakeLabelPill(label, color);
            Canvas.SetLeft(pill, from.X);
            Canvas.SetTop(pill, Math.Max(8, from.Y - 32));
            g.Children.Add(pill);
        }
        return g;
    }

    static UIElement BuildRectElement(double x, double y, double w, double h, Color color, bool fill, double stroke, string? label)
    {
        var g = new Canvas { IsHitTestVisible = false };
        var box = new Border
        {
            Width = w, Height = h,
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(color),
            BorderThickness = new Thickness(stroke),
            Background = fill ? new SolidColorBrush(Color.FromArgb(0x22, color.R, color.G, color.B)) : Brushes.Transparent,
            Effect = MakeHalo()
        };
        Canvas.SetLeft(box, x);
        Canvas.SetTop(box, y);
        g.Children.Add(box);

        if (label != null)
        {
            var pill = MakeLabelPill(label, color);
            Canvas.SetLeft(pill, x);
            Canvas.SetTop(pill, Math.Max(8, y - 32));
            g.Children.Add(pill);
        }
        return g;
    }

    static Border MakeLabelPill(string text, Color accent, double fontSize = 13) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x14, 0x15, 0x1A)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, accent.R, accent.G, accent.B)),
        BorderThickness = new Thickness(1.2),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(10, 4, 10, 4),
        MaxWidth = 360,
        IsHitTestVisible = false,
        Effect = MakeHalo(),
        Child = new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        }
    };

    static DropShadowEffect MakeHalo() => new()
    {
        Color = Colors.Black,
        BlurRadius = 8,
        ShadowDepth = 1,
        Opacity = 0.72
    };

    static Color ParseColor(string? s, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        var k = s.Trim().ToLowerInvariant();
        return k switch
        {
            "red" => Color.FromRgb(0xFF, 0x45, 0x3A),
            "orange" => Color.FromRgb(0xFF, 0x9F, 0x0A),
            "yellow" => Color.FromRgb(0xFF, 0xD6, 0x0A),
            "green" => Color.FromRgb(0x30, 0xD1, 0x58),
            "cyan" or "teal" => Color.FromRgb(0x32, 0xAD, 0xE6),
            "blue" => Color.FromRgb(0x0A, 0x84, 0xFF),
            "purple" or "violet" => Color.FromRgb(0xBF, 0x5A, 0xF2),
            "pink" or "magenta" => Color.FromRgb(0xFF, 0x37, 0x5F),
            "white" => Colors.White,
            _ => TryHex(k, fallback)
        };
    }

    static Color TryHex(string s, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(s); }
        catch { return fallback; }
    }
}

// Compact floating Liquid Glass toolbar for Screen Canvas (docked bottom-center, draggable).
// Excluded from screen capture (WDA_EXCLUDEFROMCAPTURE) so Gemini never sees the toolbar UI
// and so we can sample what's behind the pill for real-time frosted glass blur.
sealed class CanvasToolbarWindow : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int m);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BmpInfo bi, uint usage);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    [StructLayout(LayoutKind.Sequential)]
    struct BmpInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, XPpm, YPpm, ClrUsed, ClrImportant; }

    static readonly Color[] Swatches =
    [
        Color.FromRgb(0xFF, 0x45, 0x3A), // Red
        Color.FromRgb(0xFF, 0xD6, 0x0A), // Yellow
        Color.FromRgb(0x32, 0xAD, 0xE6), // Cyan
        Color.FromRgb(0x30, 0xD1, 0x58), // Green
        Colors.White
    ];

    readonly Border _pill;
    readonly Button _modeBtn;
    readonly Button _dimBtn;
    readonly Dictionary<CanvasTool, Button> _toolBtns = [];
    readonly List<(Color c, Border b)> _swatchBorders = [];

    // live Liquid Glass state (same 1/6-scale box blur as Island's pill)
    const int GlassScale = 4;
    IntPtr _memDc, _memBmp;
    int _gw, _gh;
    byte[] _px = [], _tmp = [];
    WriteableBitmap? _glass;
    readonly DispatcherTimer _glassTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public event Action? ToggleDrawMode;
    public event Action<CanvasTool>? ToolPicked;
    public event Action<Color>? ColorPicked;
    public event Action? ToggleDim;
    public event Action? UndoClicked;
    public event Action? ClearClicked;
    public event Action? AskChatClicked;
    public event Action? TalkClicked;
    public event Action? CloseClicked;

    public CanvasToolbarWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        Foreground = Brushes.White;

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 /*TOOLWINDOW*/);
            SetWindowDisplayAffinity(h, 0x11 /*WDA_EXCLUDEFROMCAPTURE*/);
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 6, 10, 6) };

        _modeBtn = MakeChip("Draw", "Toggle Draw vs Click-through (Esc)");
        _modeBtn.Click += (_, _) => ToggleDrawMode?.Invoke();
        row.Children.Add(_modeBtn);
        row.Children.Add(Sep());

        AddTool(row, CanvasTool.Pen, "\uEE56", "Pen");
        AddTool(row, CanvasTool.Highlighter, "\uE7E6", "Highlighter");
        AddTool(row, CanvasTool.Arrow, "\uE72A", "Arrow");
        AddTool(row, CanvasTool.Rect, "\uE739", "Box");
        AddTool(row, CanvasTool.Eraser, "\uE75C", "Eraser");
        row.Children.Add(Sep());

        foreach (var c in Swatches)
        {
            var col = c;
            var dot = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(col),
                BorderThickness = new Thickness(1.5),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(3, 0, 3, 0),
                Cursor = Cursors.Hand
            };
            dot.MouseLeftButtonDown += (_, ev) =>
            {
                ev.Handled = true;
                SetActiveColor(col);
                ColorPicked?.Invoke(col);
            };
            _swatchBorders.Add((col, dot));
            row.Children.Add(dot);
        }
        row.Children.Add(Sep());

        _dimBtn = MakeIcon("\uE708", "Toggle dim whiteboard backdrop");
        _dimBtn.Click += (_, _) => ToggleDim?.Invoke();
        row.Children.Add(_dimBtn);

        var undo = MakeIcon("\uE7A7", "Undo (Ctrl+Z)");
        undo.Click += (_, _) => UndoClicked?.Invoke();
        row.Children.Add(undo);

        var clear = MakeIcon("\uE74D", "Clear canvas");
        clear.Click += (_, _) => ClearClicked?.Invoke();
        row.Children.Add(clear);
        row.Children.Add(Sep());

        var ask = MakeChip("\u2726 Ask", "Send drawing to Gemini chat");
        ask.Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF));
        ask.Click += (_, _) => AskChatClicked?.Invoke();
        row.Children.Add(ask);

        var talk = MakeIcon("\uE720", "Talk to Gemini about your drawing");
        talk.Click += (_, _) => TalkClicked?.Invoke();
        row.Children.Add(talk);

        var close = MakeIcon("\uE711", "Close canvas");
        close.Click += (_, _) => CloseClicked?.Invoke();
        row.Children.Add(close);

        // Liquid Glass layers matching Island's Pill: smoke tint + specular sheen + frosted rim
        var tint = new Border
        {
            CornerRadius = new CornerRadius(22),
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(
                Color.FromArgb(0x80, 0x10, 0x10, 0x14),
                Color.FromArgb(0xA6, 0x06, 0x06, 0x09),
                90)
        };
        var sheen = new Border
        {
            CornerRadius = new CornerRadius(22),
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x30, 255, 255, 255), 0.0),
                new(Color.FromArgb(0x08, 255, 255, 255), 0.45),
                new(Color.FromArgb(0x00, 255, 255, 255), 0.50),
                new(Color.FromArgb(0x0C, 255, 255, 255), 1.0)
            }, 90)
        };
        var rimBrush = new LinearGradientBrush(
            Color.FromArgb(0x4D, 255, 255, 255),
            Color.FromArgb(0x18, 255, 255, 255),
            90);

        var inner = new Grid();
        inner.Children.Add(tint);
        inner.Children.Add(sheen);
        inner.Children.Add(row);

        _pill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x12, 0x13, 0x18)),
            BorderBrush = rimBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(23),
            Margin = new Thickness(12),
            Child = inner,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 5, Opacity = 0.55 }
        };
        _pill.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource == _pill || e.OriginalSource == row || e.OriginalSource == inner)
                try { DragMove(); } catch { }
        };
        Content = _pill;

        SetActiveTool(CanvasTool.Pen);
        SetActiveColor(Swatches[0]);

        Loaded += (_, _) =>
        {
            PositionBottomCenter();
            InitGlass();
        };
        LocationChanged += (_, _) => CaptureGlass();
        Closed += (_, _) => DisposeGlass();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { ToggleDrawMode?.Invoke(); e.Handled = true; }
            else if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { UndoClicked?.Invoke(); e.Handled = true; }
        };
    }

    void InitGlass()
    {
        double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double pw = _pill.ActualWidth, ph = _pill.ActualHeight;
        if (pw < 10 || ph < 10) return;
        _gw = Math.Max(4, (int)(pw * s / GlassScale));
        _gh = Math.Max(4, (int)(ph * s / GlassScale));
        var screen = GetDC(IntPtr.Zero);
        _memDc = CreateCompatibleDC(screen);
        _memBmp = CreateCompatibleBitmap(screen, _gw, _gh);
        SelectObject(_memDc, _memBmp);
        SetStretchBltMode(_memDc, 4 /*HALFTONE*/);
        ReleaseDC(IntPtr.Zero, screen);

        _px = new byte[_gw * _gh * 4];
        _tmp = new byte[_px.Length];
        _glass = new WriteableBitmap(_gw, _gh, 96, 96, PixelFormats.Bgr32, null);
        var brush = new ImageBrush(_glass) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.Linear);
        _pill.Background = brush;

        _glassTimer.Tick += (_, _) => CaptureGlass();
        _glassTimer.Start();
        CaptureGlass();
    }

    void CaptureGlass()
    {
        if (_glass == null || _memDc == IntPtr.Zero || !IsVisible) return;
        double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double ox = Left + _pill.Margin.Left;
        double oy = Top + _pill.Margin.Top;
        double pw = _pill.ActualWidth, ph = _pill.ActualHeight;
        if (pw < 10 || ph < 10) return;

        var screen = GetDC(IntPtr.Zero);
        StretchBlt(_memDc, 0, 0, _gw, _gh, screen, (int)(ox * s), (int)(oy * s), (int)(pw * s), (int)(ph * s), 0x00CC0020);
        ReleaseDC(IntPtr.Zero, screen);

        var bi = new BmpInfo { Size = 40, Width = _gw, Height = -_gh, Planes = 1, Bits = 32 };
        GetDIBits(_memDc, _memBmp, 0, (uint)_gh, _px, ref bi, 0);
        BoxBlur(); BoxBlur();
        _glass.WritePixels(new Int32Rect(0, 0, _gw, _gh), _px, _gw * 4, 0);
    }

    void BoxBlur()
    {
        const int r = 2;
        for (int pass = 0; pass < 2; pass++)
        {
            bool horiz = pass == 0;
            var src = horiz ? _px : _tmp; var dst = horiz ? _tmp : _px;
            for (int y = 0; y < _gh; y++)
                for (int x = 0; x < _gw; x++)
                {
                    int b = 0, g = 0, rr = 0, n = 0;
                    for (int k = -r; k <= r; k++)
                    {
                        int xx = horiz ? Math.Clamp(x + k, 0, _gw - 1) : x;
                        int yy = horiz ? y : Math.Clamp(y + k, 0, _gh - 1);
                        int i = (yy * _gw + xx) * 4;
                        b += src[i]; g += src[i + 1]; rr += src[i + 2]; n++;
                    }
                    int o = (y * _gw + x) * 4;
                    dst[o] = (byte)(b / n); dst[o + 1] = (byte)(g / n); dst[o + 2] = (byte)(rr / n); dst[o + 3] = 255;
                }
        }
    }

    void DisposeGlass()
    {
        _glassTimer.Stop();
        if (_memBmp != IntPtr.Zero) { DeleteObject(_memBmp); _memBmp = IntPtr.Zero; }
        if (_memDc != IntPtr.Zero) { DeleteDC(_memDc); _memDc = IntPtr.Zero; }
        _glass = null;
    }

    public void PositionBottomCenter()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - 16;
    }

    public void SyncState(bool drawMode, bool dimBackdrop)
    {
        _modeBtn.Content = drawMode ? "Drawing" : "Click-through";
        _modeBtn.Background = drawMode
            ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58))
            : new SolidColorBrush(Color.FromArgb(0x20, 255, 255, 255));
        _dimBtn.Background = dimBackdrop
            ? new SolidColorBrush(Color.FromArgb(0x44, 0x0A, 0x84, 0xFF))
            : Brushes.Transparent;
    }

    public void SetActiveTool(CanvasTool tool)
    {
        foreach (var (t, b) in _toolBtns)
            b.Background = t == tool ? new SolidColorBrush(Color.FromArgb(0x36, 255, 255, 255)) : Brushes.Transparent;
    }

    public void SetActiveColor(Color color)
    {
        foreach (var (c, b) in _swatchBorders)
            b.BorderBrush = c == color ? Brushes.White : Brushes.Transparent;
    }

    void AddTool(StackPanel row, CanvasTool tool, string glyph, string tip)
    {
        var b = MakeIcon(glyph, tip);
        b.Click += (_, _) => { SetActiveTool(tool); ToolPicked?.Invoke(tool); };
        _toolBtns[tool] = b;
        row.Children.Add(b);
    }

    static Button MakeIcon(string glyph, string tip) => new()
    {
        Content = glyph,
        ToolTip = tip,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = 14,
        Foreground = Brushes.White,
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Width = 30, Height = 30,
        Margin = new Thickness(1, 0, 1, 0),
        Cursor = Cursors.Hand,
        Template = RoundedBtnTemplate(15)
    };

    static Button MakeChip(string text, string tip) => new()
    {
        Content = text,
        ToolTip = tip,
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brushes.White,
        Background = new SolidColorBrush(Color.FromArgb(0x20, 255, 255, 255)),
        BorderThickness = new Thickness(0),
        Height = 28,
        Padding = new Thickness(11, 0, 11, 0),
        Margin = new Thickness(2, 0, 2, 0),
        Cursor = Cursors.Hand,
        Template = RoundedBtnTemplate(14)
    };

    static Border Sep() => new()
    {
        Width = 1, Height = 18,
        Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
        Margin = new Thickness(6, 0, 6, 0)
    };

    static ControlTemplate RoundedBtnTemplate(double radius)
    {
        var tpl = new ControlTemplate(typeof(Button));
        var b = new FrameworkElementFactory(typeof(Border), "bd");
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        b.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        b.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        b.AppendChild(cp);
        tpl.VisualTree = b;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(0x45, 255, 255, 255)), "bd"));
        hover.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "bd"));
        tpl.Triggers.Add(hover);
        return tpl;
    }
}
