using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Island;

// Phase 2: Signature Screen-to-Widget Region Selector
// Supports multi-monitor virtual desktop, per-monitor DPI, resizable selection rectangle,
// Escape to cancel, exclusion of Island's own windows, preview + instruction prompt bar,
// and clear indication of what is being shared.
sealed class ScreenToWidgetOverlay : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    readonly Canvas _canvas = new() { Background = new SolidColorBrush(Color.FromArgb(0x55, 0x06, 0x08, 0x0C)) };
    readonly System.Windows.Controls.Primitives.Thumb _resize = new()
    {
        Width = 18, Height = 18, Cursor = Cursors.SizeNWSE,
        Background = Brushes.DeepSkyBlue, ToolTip = "Drag to resize the selected area",
        Visibility = Visibility.Collapsed
    };
    readonly Rectangle _selectionRect = new()
    {
        Stroke = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
        StrokeThickness = 2,
        Fill = new SolidColorBrush(Color.FromArgb(0x18, 0x38, 0xBD, 0xF8)),
        RadiusX = 8,
        RadiusY = 8,
        Visibility = Visibility.Collapsed
    };

    readonly Border _promptCard;
    readonly Image _previewImg = new() { MaxHeight = 110, Stretch = Stretch.Uniform };
    readonly TextBox _promptInput = new()
    {
        FontSize = 13,
        Foreground = Brushes.White,
        CaretBrush = Brushes.White,
        Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x38, 0xBD, 0xF8)),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10, 7, 10, 7)
    };
    readonly TextBlock _dimsBadge = new()
    {
        FontSize = 11,
        Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
        VerticalAlignment = VerticalAlignment.Center
    };

    bool _dragging;
    Point _startDip;
    Rect _selDip;
    byte[]? _capturedJpeg;

    public event Action<byte[], string>? RegionConfirmed;
    public event Action? Cancelled;

    public ScreenToWidgetOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;

        // Span full multi-monitor virtual desktop
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            try { SetWindowDisplayAffinity(hwnd, 0x11 /*WDA_EXCLUDEFROMCAPTURE*/); } catch { }
        };

        var banner = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x0E, 0x12, 0x18)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14, 7, 14, 7),
            Child = new TextBlock
            {
                Text = "Drag a rectangle around anything on screen · Esc to cancel",
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold
            }
        };
        Canvas.SetLeft(banner, Math.Max(24, SystemParameters.PrimaryScreenWidth / 2 - 190 - Left));
        Canvas.SetTop(banner, Math.Max(24, 54 - Top));
        _canvas.Children.Add(banner);
        _canvas.Children.Add(_selectionRect);

        // Floating confirmation + instruction card shown after selection
        var stack = new StackPanel();
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition());
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.Children.Add(new TextBlock
        {
            Text = "Screen-to-Widget · Selected region only",
            Foreground = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(_dimsBadge, 1);
        topRow.Children.Add(_dimsBadge);
        stack.Children.Add(topRow);

        var previewBorder = new Border
        {
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0x00, 0x00)),
            Margin = new Thickness(0, 0, 0, 8),
            Child = _previewImg
        };
        stack.Children.Add(previewBorder);

        stack.Children.Add(_promptInput);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var reselectBtn = MakeButton("Reselect", false);
        reselectBtn.Click += (_, _) => ResetSelection();
        var cancelBtn = MakeButton("Cancel", false);
        cancelBtn.Click += (_, _) => CancelOverlay();
        var goBtn = MakeButton("Create Widget", true);
        goBtn.Click += (_, _) => ConfirmSelection();
        btnRow.Children.Add(reselectBtn);
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(goBtn);
        stack.Children.Add(btnRow);

        _promptCard = new Border
        {
            Width = 380,
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x0D, 0x10, 0x16)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x38, 0xBD, 0xF8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14),
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.Arrow,
            Child = stack
        };
        _canvas.Children.Add(_promptCard);
        _canvas.Children.Add(_resize);
        _resize.DragStarted += (_, _) =>
        {
            _capturedJpeg = null;
            _promptCard.Visibility = Visibility.Collapsed;
        };
        _resize.DragDelta += (_, _) =>
        {
            var pointer = Mouse.GetPosition(_canvas);
            _selDip.Width = Math.Clamp(pointer.X - _selDip.X, 24, Math.Max(24, ActualWidth - _selDip.X));
            _selDip.Height = Math.Clamp(pointer.Y - _selDip.Y, 24, Math.Max(24, ActualHeight - _selDip.Y));
            _selectionRect.Width = _selDip.Width;
            _selectionRect.Height = _selDip.Height;
            PositionGrip();
        };
        _resize.DragCompleted += (_, _) => { if (IsVisible) CaptureRegionAndShowPrompt(); };

        Content = _canvas;

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        KeyDown += OnKey;
        _promptInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; ConfirmSelection(); }
            else if (e.Key == Key.Escape) { e.Handled = true; CancelOverlay(); }
        };
    }

    static Button MakeButton(string text, bool primary) => new()
    {
        Content = text,
        Margin = new Thickness(6, 0, 0, 0),
        Padding = new Thickness(12, 6, 12, 6),
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Cursor = Cursors.Hand,
        Foreground = Brushes.White,
        Background = new SolidColorBrush(primary ? Color.FromRgb(0x0A, 0x84, 0xFF) : Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
        BorderThickness = new Thickness(0)
    };

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelOverlay();
        }
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_promptCard.Visibility == Visibility.Visible || _resize.IsDragging) return;
        _startDip = e.GetPosition(_canvas);
        _selDip = new Rect(_startDip, _startDip);
        _dragging = true;
        _selectionRect.Visibility = Visibility.Visible;
        Canvas.SetLeft(_selectionRect, _startDip.X);
        Canvas.SetTop(_selectionRect, _startDip.Y);
        _selectionRect.Width = 1;
        _selectionRect.Height = 1;
        CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var pointer = e.GetPosition(_canvas);
        var cur = new Point(Math.Clamp(pointer.X, 0, ActualWidth), Math.Clamp(pointer.Y, 0, ActualHeight));
        double x = Math.Min(_startDip.X, cur.X);
        double y = Math.Min(_startDip.Y, cur.Y);
        double w = Math.Max(4, Math.Abs(cur.X - _startDip.X));
        double h = Math.Max(4, Math.Abs(cur.Y - _startDip.Y));
        _selDip = new Rect(x, y, w, h);
        Canvas.SetLeft(_selectionRect, x);
        Canvas.SetTop(_selectionRect, y);
        _selectionRect.Width = w;
        _selectionRect.Height = h;
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        if (_selDip.Width < 24 || _selDip.Height < 24)
        {
            _selectionRect.Visibility = Visibility.Collapsed;
            return;
        }
        CaptureRegionAndShowPrompt();
    }

    void PositionGrip()
    {
        Canvas.SetLeft(_resize, _selDip.Right - 12);
        Canvas.SetTop(_resize, _selDip.Bottom - 12);
        _resize.Visibility = Visibility.Visible;
    }

    void ResetSelection()
    {
        _resize.Visibility = Visibility.Collapsed;
        _previewImg.Source = null;
        _capturedJpeg = null;
        _promptCard.Visibility = Visibility.Collapsed;
        _selectionRect.Visibility = Visibility.Collapsed;
        Cursor = Cursors.Cross;
    }

    void CancelOverlay()
    {
        Close();
        Cancelled?.Invoke();
    }

    void CaptureRegionAndShowPrompt()
    {
        try
        {
            var topLeftScreen = _canvas.PointToScreen(new Point(_selDip.X, _selDip.Y));
            var botRightScreen = _canvas.PointToScreen(new Point(_selDip.Right, _selDip.Bottom));
            int px = (int)Math.Round(topLeftScreen.X);
            int py = (int)Math.Round(topLeftScreen.Y);
            int pw = Math.Max(8, (int)Math.Round(botRightScreen.X - topLeftScreen.X));
            int ph = Math.Max(8, (int)Math.Round(botRightScreen.Y - topLeftScreen.Y));

            _capturedJpeg = CaptureVirtualRegionJpeg(px, py, pw, ph);
            if (_capturedJpeg == null || _capturedJpeg.Length == 0)
            {
                ResetSelection();
                return;
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(_capturedJpeg);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            _previewImg.Source = bmp;
            _dimsBadge.Text = $"{pw} × {ph} px";

            double cardLeft = Math.Clamp(_selDip.X, 16, Math.Max(16, Width - 396));
            double cardTop = _selDip.Bottom + 12;
            if (cardTop + 260 > Height) cardTop = Math.Max(16, _selDip.Y - 260);
            Canvas.SetLeft(_promptCard, cardLeft);
            Canvas.SetTop(_promptCard, cardTop);
            _promptCard.Visibility = Visibility.Visible;
            Cursor = Cursors.Arrow;
            PositionGrip();
            _promptInput.Focus();
        }
        catch
        {
            ResetSelection();
        }
    }

    static byte[]? CaptureVirtualRegionJpeg(int px, int py, int pw, int ph)
    {
        var screen = GetDC(IntPtr.Zero);
        double scale = Math.Min(1, 1400d / Math.Max(pw, ph));
        int outW = Math.Max(1, (int)Math.Round(pw * scale));
        int outH = Math.Max(1, (int)Math.Round(ph * scale));
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, outW, outH);
        var old = SelectObject(mem, bmp);
        try
        {
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            bool captured = StretchBlt(mem, 0, 0, outW, outH, screen, px, py, pw, ph, 0x00CC0020 /*SRCCOPY*/);
            SelectObject(mem, old);
            if (!captured) return null;
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new JpegBitmapEncoder { QualityLevel = 84 };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
        finally
        {
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    void ConfirmSelection()
    {
        if (_capturedJpeg == null || _capturedJpeg.Length == 0) return;
        var jpg = _capturedJpeg;
        var prompt = _promptInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
            prompt = "Transform the selected screen region into the best interactive Liquid Glass widget (graph, flashcards, analytics table, color studio, or checklist).";
        Close();
        RegionConfirmed?.Invoke(jpg, prompt);
    }
}
