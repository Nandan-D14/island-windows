using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island;

public partial class MainWindow
{
    const int WheelPx = 168;
    const double WheelDip = 84;
    const double BarDipW = 240;

    WriteableBitmap? _wheelBmp;
    byte[]? _wheelPixels;
    double _wheelH = 220; // 0..360
    double _wheelS = 0.7; // 0..1
    double _wheelV = 0.65; // 0.12..1.0
    Canvas? _activeWheel;
    Grid? _activeBar;
    bool _dragWheel, _dragBright, _dragTint;

    static bool TryParseHexColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length != 7) return false;
        try
        {
            byte r = Convert.ToByte(s.Substring(1, 2), 16);
            byte g = Convert.ToByte(s.Substring(3, 2), 16);
            byte b = Convert.ToByte(s.Substring(5, 2), 16);
            color = Color.FromRgb(r, g, b);
            return true;
        }
        catch { return false; }
    }

    static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = v - c;
        double r1, g1, b1;
        if (h < 60) (r1, g1, b1) = (c, x, 0);
        else if (h < 120) (r1, g1, b1) = (x, c, 0);
        else if (h < 180) (r1, g1, b1) = (0, c, x);
        else if (h < 240) (r1, g1, b1) = (0, x, c);
        else if (h < 300) (r1, g1, b1) = (x, 0, c);
        else (r1, g1, b1) = (c, 0, x);
        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255), 0, 255));
    }

    static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        v = max;
        s = max == 0 ? 0 : d / max;
        if (d == 0) h = 0;
        else if (max == r) h = 60 * (((g - b) / d) % 6);
        else if (max == g) h = 60 * ((b - r) / d + 2);
        else h = 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
    }

    void SyncWheelFromSettings()
    {
        if (TryParseHexColor(_ai.IslandColor, out var c))
        {
            RgbToHsv(c, out _wheelH, out _wheelS, out _wheelV);
            _wheelV = Math.Clamp(_wheelV, 0.12, 1.0);
        }
        else
        {
            _wheelH = 220;
            _wheelS = 0;
            _wheelV = 0.72;
        }
    }

    void RenderColorWheel()
    {
        if (ColorWheelImg == null) return;
        _wheelBmp ??= new WriteableBitmap(WheelPx, WheelPx, 96, 96, PixelFormats.Bgra32, null);
        _wheelPixels ??= new byte[WheelPx * WheelPx * 4];

        double cx = WheelPx / 2.0, cy = WheelPx / 2.0, rMax = WheelPx / 2.0 - 1.5;
        for (int y = 0; y < WheelPx; y++)
        {
            double dy = y - cy;
            for (int x = 0; x < WheelPx; x++)
            {
                double dx = x - cx;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                int idx = (y * WheelPx + x) * 4;
                if (dist > rMax + 1.2)
                {
                    _wheelPixels[idx] = _wheelPixels[idx + 1] = _wheelPixels[idx + 2] = _wheelPixels[idx + 3] = 0;
                    continue;
                }
                double sat = Math.Clamp(dist / rMax, 0, 1);
                double hue = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360.0) % 360.0;
                var col = HsvToRgb(hue, sat, _wheelV);
                double edgeAlpha = dist > rMax ? Math.Clamp(1.0 - (dist - rMax) / 1.2, 0, 1) : 1.0;
                byte a = (byte)(edgeAlpha * 255);
                _wheelPixels[idx] = (byte)(col.B * a / 255);
                _wheelPixels[idx + 1] = (byte)(col.G * a / 255);
                _wheelPixels[idx + 2] = (byte)(col.R * a / 255);
                _wheelPixels[idx + 3] = a;
            }
        }
        _wheelBmp.WritePixels(new Int32Rect(0, 0, WheelPx, WheelPx), _wheelPixels, WheelPx * 4, 0);
        if (ColorWheelImg.Source == null) ColorWheelImg.Source = _wheelBmp;
        if (PopWheelImg != null && PopWheelImg.Source == null) PopWheelImg.Source = _wheelBmp;

        UpdateColorWheelUi();
    }

    void UpdateWheelGroup(System.Windows.Shapes.Ellipse? thumb, Border? brightFill, FrameworkElement? brightBar,
                          System.Windows.Shapes.Ellipse? brightThumb, Border? tintFill, FrameworkElement? tintBar,
                          System.Windows.Shapes.Ellipse? tintThumb, Color displayColor, double fallbackBarW)
    {
        if (thumb == null || brightBar == null || tintBar == null || brightFill == null || tintFill == null || brightThumb == null || tintThumb == null)
            return;

        double rad = _wheelH * Math.PI / 180.0;
        double r = (WheelDip / 2.0 - 5) * _wheelS;
        double tx = WheelDip / 2.0 + Math.Cos(rad) * r - thumb.Width / 2.0;
        double ty = WheelDip / 2.0 + Math.Sin(rad) * r - thumb.Height / 2.0;
        Canvas.SetLeft(thumb, tx);
        Canvas.SetTop(thumb, ty);
        thumb.Fill = new SolidColorBrush(displayColor);

        var fullBright = HsvToRgb(_wheelH, _wheelS, 1.0);
        brightFill.Background = new LinearGradientBrush(Color.FromRgb(0x14, 0x14, 0x1A), fullBright, 0);
        double bw = brightBar.ActualWidth > 10 ? brightBar.ActualWidth : fallbackBarW;
        double bFrac = Math.Clamp((_wheelV - 0.12) / 0.88, 0, 1);
        Canvas.SetLeft(brightThumb, Math.Clamp(bFrac * (bw - 12), 0, Math.Max(0, bw - 12)));

        tintFill.Background = new LinearGradientBrush(
            Color.FromArgb(0x24, displayColor.R, displayColor.G, displayColor.B),
            Color.FromArgb(0xF0, displayColor.R, displayColor.G, displayColor.B), 0);
        double tw = tintBar.ActualWidth > 10 ? tintBar.ActualWidth : fallbackBarW;
        double tFrac = Math.Clamp((_ai.IslandTint - 10) / 85.0, 0, 1);
        Canvas.SetLeft(tintThumb, Math.Clamp(tFrac * (tw - 12), 0, Math.Max(0, tw - 12)));
    }

    void UpdateColorWheelUi()
    {
        if (ColorWheelThumb == null || BrightnessBar == null || TintBar == null) return;

        bool hasCustom = TryParseHexColor(_ai.IslandColor, out var active);
        var displayColor = hasCustom ? active : HsvToRgb(_wheelH, _wheelS, _wheelV);

        UpdateWheelGroup(ColorWheelThumb, BrightnessFill, BrightnessBar, BrightnessThumb, TintFill, TintBar, TintThumb, displayColor, BarDipW);
        UpdateWheelGroup(PopWheelThumb, PopBrightFill, PopBrightBar, PopBrightThumb, PopTintFill, PopTintBar, PopTintThumb, displayColor, 124);

        if (hasCustom)
        {
            IslandColorDot.Background = new SolidColorBrush(active);
            IslandColorHex.Text = _ai.IslandColor.ToUpperInvariant();
            IslandColorResetBtn.Visibility = Visibility.Visible;
            if (PopHexText != null) PopHexText.Text = _ai.IslandColor.ToUpperInvariant();
            if (PopResetBtn != null) PopResetBtn.Visibility = Visibility.Visible;
        }
        else
        {
            IslandColorDot.Background = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0x5E, 0x9C, 0xFF), 0),
                    new(Color.FromRgb(0xBF, 0x5A, 0xF2), 0.5),
                    new(Color.FromRgb(0xFF, 0x37, 0x5F), 1),
                }, 45);
            IslandColorHex.Text = "Default";
            IslandColorResetBtn.Visibility = Visibility.Collapsed;
            if (PopHexText != null) PopHexText.Text = "Default";
            if (PopResetBtn != null) PopResetBtn.Visibility = Visibility.Collapsed;
        }
    }

    void CommitWheelColor(bool save)
    {
        var c = HsvToRgb(_wheelH, _wheelS, _wheelV);
        _ai.IslandColor = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        ApplyPillStyle();
        UpdateColorWheelUi();
        if (save) _ai.Save();
    }

    void PickFromWheelPoint(Point p, bool save)
    {
        double cx = WheelDip / 2.0, cy = WheelDip / 2.0;
        double dx = p.X - cx, dy = p.Y - cy;
        double rMax = WheelDip / 2.0 - 2.0;
        _wheelS = Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / rMax, 0, 1);
        _wheelH = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360.0) % 360.0;
        CommitWheelColor(save);
    }

    void PickBrightnessFromPoint(Grid bar, Point p, bool save)
    {
        double fallback = bar == PopBrightBar ? 124 : BarDipW;
        double w = bar.ActualWidth > 10 ? bar.ActualWidth : fallback;
        double frac = Math.Clamp(p.X / w, 0, 1);
        _wheelV = 0.12 + frac * 0.88;
        RenderColorWheel();
        CommitWheelColor(save);
    }

    void PickTintFromPoint(Grid bar, Point p, bool save)
    {
        double fallback = bar == PopTintBar ? 124 : BarDipW;
        double w = bar.ActualWidth > 10 ? bar.ActualWidth : fallback;
        double frac = Math.Clamp(p.X / w, 0, 1);
        _ai.IslandTint = (int)Math.Round(10 + frac * 85);
        if (!TryParseHexColor(_ai.IslandColor, out _)) CommitWheelColor(save);
        else
        {
            ApplyPillStyle();
            UpdateColorWheelUi();
            if (save) _ai.Save();
        }
    }

    void OnColorFabClick(object s, RoutedEventArgs e)
    {
        if (ColorPopover.Visibility == Visibility.Visible)
        {
            ColorPopover.Visibility = Visibility.Collapsed;
            return;
        }
        ColorPopover.Visibility = Visibility.Visible;
        RenderColorWheel();
        Dispatcher.BeginInvoke(UpdateColorWheelUi, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void OnWheelDown(object s, MouseButtonEventArgs e)
    {
        if (s is not Canvas c) return;
        _activeWheel = c;
        _dragWheel = true;
        c.CaptureMouse();
        PickFromWheelPoint(e.GetPosition(c), false);
        e.Handled = true;
    }

    void OnWheelMove(object s, MouseEventArgs e)
    {
        if (_dragWheel && _activeWheel != null) PickFromWheelPoint(e.GetPosition(_activeWheel), false);
    }

    void OnWheelUp(object s, MouseButtonEventArgs e)
    {
        if (!_dragWheel || _activeWheel == null) return;
        _dragWheel = false;
        _activeWheel.ReleaseMouseCapture();
        PickFromWheelPoint(e.GetPosition(_activeWheel), true);
        _activeWheel = null;
    }

    void OnBrightDown(object s, MouseButtonEventArgs e)
    {
        if (s is not Grid g) return;
        _activeBar = g;
        _dragBright = true;
        g.CaptureMouse();
        PickBrightnessFromPoint(g, e.GetPosition(g), false);
        e.Handled = true;
    }

    void OnBrightMove(object s, MouseEventArgs e)
    {
        if (_dragBright && _activeBar != null) PickBrightnessFromPoint(_activeBar, e.GetPosition(_activeBar), false);
    }

    void OnBrightUp(object s, MouseButtonEventArgs e)
    {
        if (!_dragBright || _activeBar == null) return;
        _dragBright = false;
        _activeBar.ReleaseMouseCapture();
        PickBrightnessFromPoint(_activeBar, e.GetPosition(_activeBar), true);
        _activeBar = null;
    }

    void OnTintDown(object s, MouseButtonEventArgs e)
    {
        if (s is not Grid g) return;
        _activeBar = g;
        _dragTint = true;
        g.CaptureMouse();
        PickTintFromPoint(g, e.GetPosition(g), false);
        e.Handled = true;
    }

    void OnTintMove(object s, MouseEventArgs e)
    {
        if (_dragTint && _activeBar != null) PickTintFromPoint(_activeBar, e.GetPosition(_activeBar), false);
    }

    void OnTintUp(object s, MouseButtonEventArgs e)
    {
        if (!_dragTint || _activeBar == null) return;
        _dragTint = false;
        _activeBar.ReleaseMouseCapture();
        PickTintFromPoint(_activeBar, e.GetPosition(_activeBar), true);
        _activeBar = null;
    }

    void OnIslandColorReset(object s, RoutedEventArgs e)
    {
        _ai.IslandColor = "";
        _ai.IslandTint = 68;
        _ai.Save();
        SyncWheelFromSettings();
        RenderColorWheel();
        ApplyPillStyle();
    }
}
