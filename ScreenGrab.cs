using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Island;

// downscaled JPEG of the primary screen (the island itself is excluded from capture)
static class ScreenGrab
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int i);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] static extern bool GetPhysicalCursorPos(out Pt p);
    [DllImport("gdi32.dll")] static extern IntPtr CreatePen(int style, int width, int color);
    [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int i);
    [DllImport("gdi32.dll")] static extern bool Ellipse(IntPtr dc, int l, int t, int r, int b);
    struct Pt { public int X, Y; }

    // ---------- private windows are blacked out before any frame leaves the PC ----------
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Rc r, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
    [DllImport("user32.dll")] static extern int FillRect(IntPtr dc, ref Rc r, IntPtr brush);
    [StructLayout(LayoutKind.Sequential)] struct Rc { public int L, T, R, B; }

    static readonly System.Text.RegularExpressions.Regex PrivateTitle = new(
        @"incognito|inprivate|private brows|password|1password|bitwarden|keepass|lastpass|dashlane|nordpass|net ?banking|bank|paypal|paytm|phonepe|google pay|\bupi\b|credit card|otp",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly HashSet<string> PrivateProcs = ["1password", "bitwarden", "keepass", "keepassxc", "lastpass", "dashlane", "nordpass", "enpass", "proton pass"];

    public static int HiddenCount { get; private set; }

    // same rule for the active-window hint Gemini gets
    public static bool IsPrivate(string title, string proc) => PrivateTitle.IsMatch(title) || PrivateProcs.Contains(proc.ToLowerInvariant());

    public static (int w, int h) DesktopSize()
    {
        var dc = GetDC(IntPtr.Zero);
        try { return (Math.Max(1, GetDeviceCaps(dc, 118)), Math.Max(1, GetDeviceCaps(dc, 117))); }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }

    public static bool IsPrivateAt(int px, int py) =>
        PrivateRects().Any(r => px >= r.L && px <= r.R && py >= r.T && py <= r.B);

    static List<Rc> PrivateRects()
    {
        var list = new List<Rc>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            if (DwmGetWindowAttribute(h, 14 /*CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var sb = new System.Text.StringBuilder(256); GetWindowText(h, sb, 256);
            var title = sb.ToString();
            bool priv = title != "" && PrivateTitle.IsMatch(title);
            if (!priv)
            {
                GetWindowThreadProcessId(h, out var pid);
                try { priv = PrivateProcs.Contains(System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant()); } catch { }
            }
            if (priv && DwmGetWindowAttribute(h, 9 /*EXTENDED_FRAME_BOUNDS*/, out Rc r, Marshal.SizeOf<Rc>()) == 0) list.Add(r);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    // ring around the mouse so "what's this?" has a target (white halo + red ring, visible on any background)
    static void DrawPointer(IntPtr dc, double scale)
    {
        if (!GetPhysicalCursorPos(out var p)) return; // physical pixels, same as DESKTOPHORZRES
        int x = (int)(p.X * scale), y = (int)(p.Y * scale), r = 22;
        var oldBrush = SelectObject(dc, GetStockObject(5 /*NULL_BRUSH*/));
        foreach (var (w, c, rr) in new[] { (7, 0xFFFFFF, r), (4, 0x5000FF, r) }) // COLORREF is 0x00BBGGRR
        {
            var pen = CreatePen(0, w, c);
            var oldPen = SelectObject(dc, pen);
            Ellipse(dc, x - rr, y - rr, x + rr, y + rr);
            SelectObject(dc, oldPen); DeleteObject(pen);
        }
        SelectObject(dc, oldBrush);
    }

    public static byte[] Jpeg(int maxWidth = 1280, int quality = 60)
    {
        var screen = GetDC(IntPtr.Zero);
        int sw = GetDeviceCaps(screen, 118), sh = GetDeviceCaps(screen, 117); // physical desktop size
        int w = Math.Min(maxWidth, sw), h = sh * w / sw;
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(mem, bmp);
        try
        {
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            StretchBlt(mem, 0, 0, w, h, screen, 0, 0, sw, sh, 0x00CC0020 /*SRCCOPY*/);
            double sc = (double)w / sw;
            var priv = PrivateRects();
            HiddenCount = priv.Count;
            foreach (var r in priv)
            {
                var rr = new Rc { L = (int)(r.L * sc), T = (int)(r.T * sc), R = (int)Math.Ceiling(r.R * sc), B = (int)Math.Ceiling(r.B * sc) };
                FillRect(mem, ref rr, GetStockObject(4 /*BLACK_BRUSH*/));
            }
            DrawPointer(mem, sc);
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    // Fast cropped capture of the exact desktop region behind a Liquid Glass widget (widget itself is excluded via WDA_EXCLUDEFROMCAPTURE)
    public static string RegionDataUrl(int px, int py, int pw, int ph, int quality = 72)
    {
        if (pw <= 4 || ph <= 4) return "";
        var screen = GetDC(IntPtr.Zero);
        int sw = GetDeviceCaps(screen, 118), sh = GetDeviceCaps(screen, 117);
        int sx = Math.Clamp(px, 0, Math.Max(0, sw - 2));
        int sy = Math.Clamp(py, 0, Math.Max(0, sh - 2));
        int cw = Math.Clamp(pw, 2, Math.Max(2, sw - sx));
        int ch = Math.Clamp(ph, 2, Math.Max(2, sh - sy));
        int outW = Math.Min(cw, 720);
        int outH = Math.Max(2, (int)Math.Round(ch * (outW / (double)cw)));

        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, outW, outH);
        var old = SelectObject(mem, bmp);
        try
        {
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            StretchBlt(mem, 0, 0, outW, outH, screen, sx, sy, cw, ch, 0x00CC0020 /*SRCCOPY*/);
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch { return ""; }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    // Fast change-gated capture: computes a quick thumbnail hash and skips JPEG encoding when static (unless force=true)
    public static byte[]? JpegIfChanged(ref ulong lastHash, int maxWidth = 1024, int quality = 58, bool force = false, bool drawPointer = true)
    {
        var screen = GetDC(IntPtr.Zero);
        int sw = GetDeviceCaps(screen, 118), sh = GetDeviceCaps(screen, 117);
        int w = Math.Min(maxWidth, sw), h = Math.Max(2, sh * w / Math.Max(1, sw));
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(mem, bmp);
        try
        {
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            StretchBlt(mem, 0, 0, w, h, screen, 0, 0, sw, sh, 0x00CC0020 /*SRCCOPY*/);
            double sc = (double)w / sw;
            var priv = PrivateRects();
            HiddenCount = priv.Count;
            foreach (var r in priv)
            {
                var rr = new Rc { L = (int)(r.L * sc), T = (int)(r.T * sc), R = (int)Math.Ceiling(r.R * sc), B = (int)Math.Ceiling(r.B * sc) };
                FillRect(mem, ref rr, GetStockObject(4 /*BLACK_BRUSH*/));
            }
            if (drawPointer) DrawPointer(mem, sc);
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            ulong hash = SampleHash(src);
            if (!force && hash == lastHash && lastHash != 0) return null;
            lastHash = hash;
            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    static ulong SampleHash(BitmapSource src)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        int stride = w * 4;
        var row = new byte[stride];
        ulong hash = 14695981039346656037UL;
        const int rows = 12, cols = 16;
        for (int r = 0; r < rows; r++)
        {
            int y = Math.Clamp((r * h) / rows, 0, h - 1);
            src.CopyPixels(new Int32Rect(0, y, w, 1), row, stride, 0);
            for (int c = 0; c < cols; c++)
            {
                int x = Math.Clamp((c * w) / cols, 0, w - 1) * 4;
                // quantize luma to 5-bit buckets so tiny subpixel noise doesn't trigger false diffs
                byte luma = (byte)(((row[x + 2] * 3 + row[x + 1] * 6 + row[x]) / 10) >> 3);
                hash ^= luma;
                hash *= 1099511628211UL;
            }
        }
        return hash == 0 ? 1UL : hash;
    }

    // Raw BGRA32 capture of a physical desktop rectangle (private windows blacked out) for local WinRT OCR
    public static (byte[] pixels, int w, int h, int sx, int sy) CaptureRegionBgra(int sx, int sy, int cw, int ch)
    {
        var screen = GetDC(IntPtr.Zero);
        int sw = GetDeviceCaps(screen, 118), sh = GetDeviceCaps(screen, 117);
        sx = Math.Clamp(sx, 0, Math.Max(0, sw - 2));
        sy = Math.Clamp(sy, 0, Math.Max(0, sh - 2));
        cw = Math.Clamp(cw, 2, Math.Max(2, sw - sx));
        ch = Math.Clamp(ch, 2, Math.Max(2, sh - sy));
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, cw, ch);
        var old = SelectObject(mem, bmp);
        try
        {
            StretchBlt(mem, 0, 0, cw, ch, screen, sx, sy, cw, ch, 0x00CC0020 /*SRCCOPY*/);
            var priv = PrivateRects();
            foreach (var r in priv)
            {
                var rr = new Rc { L = Math.Max(0, r.L - sx), T = Math.Max(0, r.T - sy), R = Math.Min(cw, r.R - sx), B = Math.Min(ch, r.B - sy) };
                if (rr.R > rr.L && rr.B > rr.T) FillRect(mem, ref rr, GetStockObject(4 /*BLACK_BRUSH*/));
            }
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var conv = src.Format == System.Windows.Media.PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var pixels = new byte[cw * ch * 4];
            conv.CopyPixels(pixels, cw * 4, 0);
            return (pixels, cw, ch, sx, sy);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    // 2x cropped zoom around physical (cx, cy) with normalized coordinate metadata for small/unnamed icons
    public static (byte[] jpg, int sx, int sy, int cw, int ch, int sw, int sh) CropZoomJpeg(int cx, int cy, int cropW = 480, int cropH = 300, int quality = 78)
    {
        var screen = GetDC(IntPtr.Zero);
        int sw = GetDeviceCaps(screen, 118), sh = GetDeviceCaps(screen, 117);
        int cw = Math.Clamp(cropW, 120, sw);
        int ch = Math.Clamp(cropH, 90, sh);
        int sx = Math.Clamp(cx - cw / 2, 0, Math.Max(0, sw - cw));
        int sy = Math.Clamp(cy - ch / 2, 0, Math.Max(0, sh - ch));
        int outW = Math.Min(cw * 2, 1024), outH = Math.Max(2, (int)Math.Round(ch * (outW / (double)cw)));
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, outW, outH);
        var old = SelectObject(mem, bmp);
        try
        {
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            StretchBlt(mem, 0, 0, outW, outH, screen, sx, sy, cw, ch, 0x00CC0020 /*SRCCOPY*/);
            double sc = (double)outW / cw;
            foreach (var r in PrivateRects())
            {
                var rr = new Rc
                {
                    L = (int)Math.Max(0, (r.L - sx) * sc), T = (int)Math.Max(0, (r.T - sy) * sc),
                    R = (int)Math.Min(outW, Math.Ceiling((r.R - sx) * sc)), B = (int)Math.Min(outH, Math.Ceiling((r.B - sy) * sc))
                };
                if (rr.R > rr.L && rr.B > rr.T) FillRect(mem, ref rr, GetStockObject(4 /*BLACK_BRUSH*/));
            }
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return (ms.ToArray(), sx, sy, cw, ch, sw, sh);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    // 2x zoomed square crop around (cx, cy) with a subtle 0..100 coordinate grid for pinpointing tiny unnamed icons
    public static (byte[] jpg, int sx, int sy, int cw, int ch) CropZoomGridJpeg(int cx, int cy, int cropSize = 320, int quality = 82)
    {
        var screen = GetDC(IntPtr.Zero);
        int sw = GetDeviceCaps(screen, 118), sh = GetDeviceCaps(screen, 117);
        int cw = Math.Clamp(cropSize, 160, Math.Min(sw, sh));
        int ch = cw;
        int sx = Math.Clamp(cx - cw / 2, 0, Math.Max(0, sw - cw));
        int sy = Math.Clamp(cy - ch / 2, 0, Math.Max(0, sh - ch));
        int outW = Math.Min(cw * 2, 640), outH = outW;
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, outW, outH);
        var old = SelectObject(mem, bmp);
        try
        {
            SetStretchBltMode(mem, 4 /*HALFTONE*/);
            StretchBlt(mem, 0, 0, outW, outH, screen, sx, sy, cw, ch, 0x00CC0020 /*SRCCOPY*/);
            double sc = (double)outW / cw;
            foreach (var r in PrivateRects())
            {
                var rr = new Rc
                {
                    L = (int)Math.Max(0, (r.L - sx) * sc), T = (int)Math.Max(0, (r.T - sy) * sc),
                    R = (int)Math.Min(outW, Math.Ceiling((r.R - sx) * sc)), B = (int)Math.Min(outH, Math.Ceiling((r.B - sy) * sc))
                };
                if (rr.R > rr.L && rr.B > rr.T) FillRect(mem, ref rr, GetStockObject(4 /*BLACK_BRUSH*/));
            }
            // Subtle 25/50/75 crosshair lines so the vision model reads 0..100 coordinates accurately
            var gridPen = CreatePen(2 /*PS_DOT*/, 1, 0xF8BD38); // cyan-sky COLORREF
            var oldPen = SelectObject(mem, gridPen);
            foreach (int pct in new[] { 25, 50, 75 })
            {
                int p = outW * pct / 100;
                MoveToEx(mem, p, 0, IntPtr.Zero); LineTo(mem, p, outH);
                MoveToEx(mem, 0, p, IntPtr.Zero); LineTo(mem, outW, p);
            }
            SelectObject(mem, oldPen); DeleteObject(gridPen);
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return (ms.ToArray(), sx, sy, cw, ch);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    [DllImport("gdi32.dll")] static extern bool MoveToEx(IntPtr dc, int x, int y, IntPtr prev);
    [DllImport("gdi32.dll")] static extern bool LineTo(IntPtr dc, int x, int y);
}
