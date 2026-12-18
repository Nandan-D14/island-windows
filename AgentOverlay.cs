using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Island;

// Lightweight click-through full-screen overlay for:
//  1. Set-of-Mark numbered control badges (1..N) — excluded from normal capture unless needed
//  2. Dedicated animated Blue AI Pointer + Click Ripple so you always see what Island is doing
sealed class AgentOverlayWindow : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);

    readonly Canvas _root = new() { IsHitTestVisible = false };
    readonly Canvas _badgeLayer = new() { IsHitTestVisible = false };
    readonly Grid _pointer = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly DispatcherTimer _pointerHideTimer = new() { Interval = TimeSpan.FromSeconds(1.8) };
    IntPtr _hwnd;
    double _dpi = 1.0;

    public AgentOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Left = 0; Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        _root.Children.Add(_badgeLayer);
        BuildPointerVisual();
        _root.Children.Add(_pointer);
        Content = _root;

        _pointerHideTimer.Tick += (_, _) => { _pointerHideTimer.Stop(); _pointer.Visibility = Visibility.Collapsed; CheckAutoHide(); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            // WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            int ex = GetWindowLong(_hwnd, -20);
            SetWindowLong(_hwnd, -20, ex | 0x20 | 0x80000 | 0x80 | 0x08000000);
            SetExcludeFromCapture(true);
            _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        };
    }

    public void SetExcludeFromCapture(bool exclude)
    {
        if (_hwnd != IntPtr.Zero)
            try { SetWindowDisplayAffinity(_hwnd, exclude ? 0x11u : 0x00u); } catch { }
    }

    void BuildPointerVisual()
    {
        // Crisp blue Skydive-style pointer arrow + subtle halo
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,0 L 0,20 L 5.2,15.4 L 8.8,23 L 11.8,21.6 L 8.2,14 L 14.8,14 Z"),
            Fill = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            Stroke = Brushes.White,
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(0x02, 0x84, 0xC7),
                BlurRadius = 10,
                ShadowDepth = 0,
                Opacity = 0.75
            }
        };
        var tag = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x0F, 0x17, 0x2A)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, 0x38, 0xBD, 0xF8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(16, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = "AI",
                Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0xF2, 0xFE)),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold
            }
        };
        _pointer.Children.Add(arrow);
        _pointer.Children.Add(tag);
    }

    void EnsureShown()
    {
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        if (!IsVisible) Show();
        if (_hwnd != IntPtr.Zero) _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
    }

    void CheckAutoHide()
    {
        if (_badgeLayer.Children.Count == 0 && _pointer.Visibility != Visibility.Visible && _root.Children.Count <= 2)
            Hide();
    }

    public void MovePointerPhysical(int px, int py, string? label = null)
    {
        EnsureShown();
        double lx = px / _dpi, ly = py / _dpi;
        Canvas.SetLeft(_pointer, lx);
        Canvas.SetTop(_pointer, ly);
        if (_pointer.Children.Count > 1 && _pointer.Children[1] is Border b && b.Child is TextBlock tb)
            tb.Text = string.IsNullOrWhiteSpace(label) ? "AI" : (label.Length > 20 ? label[..20] + "…" : label);
        _pointer.Visibility = Visibility.Visible;
        _pointerHideTimer.Stop();
        _pointerHideTimer.Start();
    }

    public void ShowClickRipplePhysical(int px, int py, bool snapped = false)
    {
        EnsureShown();
        double lx = px / _dpi, ly = py / _dpi;
        var ring = new Ellipse
        {
            Width = 14, Height = 14,
            Stroke = new SolidColorBrush(snapped ? Color.FromRgb(0x34, 0xD3, 0x99) : Color.FromRgb(0x38, 0xBD, 0xF8)),
            StrokeThickness = 2.5,
            Fill = new SolidColorBrush(snapped ? Color.FromArgb(0x33, 0x34, 0xD3, 0x99) : Color.FromArgb(0x33, 0x38, 0xBD, 0xF8)),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1)
        };
        Canvas.SetLeft(ring, lx - 7);
        Canvas.SetTop(ring, ly - 7);
        _root.Children.Add(ring);

        var dur = TimeSpan.FromMilliseconds(360);
        var scale = new DoubleAnimation(1, 3.2, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var fade = new DoubleAnimation(0.95, 0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        fade.Completed += (_, _) => { _root.Children.Remove(ring); CheckAutoHide(); };
        ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, scale);
        ring.BeginAnimation(OpacityProperty, fade);
    }

    // Render Set-of-Mark numbered pill badges (1..N) onto clickable controls
    public void ShowBadges(IReadOnlyList<AgentGrounder.UiTarget> targets, bool visibleInScreenshots = false)
    {
        EnsureShown();
        SetExcludeFromCapture(!visibleInScreenshots);
        _badgeLayer.Children.Clear();
        foreach (var t in targets)
        {
            double x = Math.Max(2, t.L / _dpi - 4);
            double y = Math.Max(2, t.T / _dpi - 4);
            var pill = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x0C, 0x4A, 0x6E)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(5, 1, 5, 1),
                Child = new TextBlock
                {
                    Text = t.Id.ToString(),
                    Foreground = Brushes.White,
                    FontSize = 11,
                    FontWeight = FontWeights.Bold
                }
            };
            Canvas.SetLeft(pill, x);
            Canvas.SetTop(pill, y);
            _badgeLayer.Children.Add(pill);
        }
    }

    public void ClearBadges()
    {
        _badgeLayer.Children.Clear();
        SetExcludeFromCapture(true);
        CheckAutoHide();
    }
}
