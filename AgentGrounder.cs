using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Island;

// Checked Clicks + Set-of-Mark Grounding:
//  - Scans visible clickable UI Automation controls in the active window
//  - Falls back to built-in WinRT Windows.Media.Ocr (zero API cost) for web/canvas/Electron buttons
//  - Snaps off-target model clicks to the exact matching control center (with strict radius guard for destructive controls)
//  - Reads the real control actually sitting under any point before clicking (real-button safety check)
static class AgentGrounder
{
    public sealed record UiTarget(
        int Id, string Name, string Kind,
        int Cx, int Cy, int L, int T, int R, int B,
        bool FromOcr);

    public sealed record ClickResolution(
        int Px, int Py, bool Snapped, string MatchedLabel,
        string ActualUnderCursor, bool ActualIsRisky, string RiskReason,
        bool NeedsVisualRefine = false);

    static readonly Regex RiskyWord = new(
        @"\b(send|post|reply|publish|tweet|submit|buy|purchase|checkout|place order|pay|transfer|delete|remove|trash|discard|erase|uninstall|format|sign out|log out|logout|close tab|quit|exit|unsubscribe|unfollow)\b",
        RegexOptions.IgnoreCase);

    static readonly Regex SearchOrSafe = new(
        @"\b(search|address|url|find|filter|query|ask|explore)\b",
        RegexOptions.IgnoreCase);

    static readonly ControlType[] InteractiveTypes =
    [
        ControlType.Button, ControlType.Hyperlink, ControlType.MenuItem, ControlType.TabItem,
        ControlType.CheckBox, ControlType.RadioButton, ControlType.Edit, ControlType.ComboBox,
        ControlType.ListItem, ControlType.TreeItem, ControlType.Slider, ControlType.SplitButton
    ];

    static readonly Lazy<OcrEngine?> LazyOcr = new(() =>
    {
        try { return OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")); }
        catch { return null; }
    });

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Rect32 r, int size);
    [StructLayout(LayoutKind.Sequential)] struct Rect32 { public int L, T, R, B; }

    public static bool IsRiskyLabel(string text) =>
        !string.IsNullOrWhiteSpace(text) && RiskyWord.IsMatch(text) && !SearchOrSafe.IsMatch(text);

    // Inspect the real UIA element directly under physical (px, py)
    public static (string name, string kind, Rect bounds) ElementAt(int px, int py)
    {
        try
        {
            var el = AutomationElement.FromPoint(new System.Windows.Point(px, py));
            if (el == null) return ("", "", Rect.Empty);
            var name = (el.Current.Name ?? "").Trim();
            var kind = el.Current.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "";
            var r = el.Current.BoundingRectangle;
            // Walk up 1 parent if inner text/icon inside a named button
            if (name == "" || kind is "Text" or "Image")
            {
                try
                {
                    var p = TreeWalker.ControlViewWalker.GetParent(el);
                    if (p != null)
                    {
                        var pn = (p.Current.Name ?? "").Trim();
                        var pk = p.Current.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "";
                        if (pn != "" && pk is "Button" or "Hyperlink" or "MenuItem" or "TabItem" or "ListItem" or "SplitButton")
                        {
                            name = pn;
                            kind = pk;
                            r = p.Current.BoundingRectangle;
                        }
                    }
                }
                catch { }
            }
            return (name, kind, r);
        }
        catch { return ("", "", Rect.Empty); }
    }

    // Fast UIA scan of clickable/interactive controls in a window (includes small unnamed icon buttons + HelpText/AutomationId fallbacks)
    public static List<UiTarget> ScanWindowTargets(IntPtr hwnd, int maxCount = 90)
    {
        var list = new List<UiTarget>();
        if (hwnd == IntPtr.Zero) return list;
        var (sw, sh) = ScreenGrab.DesktopSize();
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return list;
            var cond = new OrCondition(InteractiveTypes.Select(t => (System.Windows.Automation.Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
            var found = root.FindAll(TreeScope.Descendants, cond);
            int id = 1;
            foreach (AutomationElement el in found)
            {
                if (list.Count >= maxCount) break;
                try
                {
                    if (el.Current.IsOffscreen || !el.Current.IsEnabled) continue;
                    var r = el.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsNaN(r.Width) || r.Width < 8 || r.Height < 8 || r.Width > sw * 0.92 || r.Height > sh * 0.85) continue;
                    int l = Math.Clamp((int)Math.Round(r.Left), 0, sw - 1);
                    int t = Math.Clamp((int)Math.Round(r.Top), 0, sh - 1);
                    int ri = Math.Clamp((int)Math.Round(r.Right), 0, sw - 1);
                    int b = Math.Clamp((int)Math.Round(r.Bottom), 0, sh - 1);
                    int cx = (l + ri) / 2, cy = (t + b) / 2;
                    if (cx < 2 || cy < 2 || cx >= sw - 2 || cy >= sh - 2) continue;
                    if (ScreenGrab.IsPrivateAt(cx, cy)) continue;
                    var name = (el.Current.Name ?? "").Trim();
                    if (name == "") name = (el.Current.HelpText ?? "").Trim();
                    if (name == "")
                    {
                        var aid = (el.Current.AutomationId ?? "").Trim();
                        if (aid.Length >= 2 && aid.Length <= 40 && !Regex.IsMatch(aid, @"^[0-9a-f\-_]+$", RegexOptions.IgnoreCase))
                            name = aid;
                    }
                    var kind = el.Current.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "Control";
                    bool smallIcon = kind is "Button" or "Hyperlink" or "MenuItem" or "TabItem" or "SplitButton" && r.Width <= 120 && r.Height <= 84;
                    if (name == "" && !smallIcon && kind is not ("Edit" or "Slider" or "ComboBox")) continue;
                    if (name.Length > 64) name = name[..64];
                    // Deduplicate controls whose centers are within 8px of an existing one
                    if (list.Any(x => Math.Abs(x.Cx - cx) < 8 && Math.Abs(x.Cy - cy) < 8)) continue;
                    list.Add(new UiTarget(id++, name != "" ? name : (smallIcon ? "Icon" : kind), kind, cx, cy, l, t, ri, b, FromOcr: false));
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    // Local WinRT OCR scan around a region (or active window) to catch unlabelled web/canvas/Electron buttons
    public static async Task<List<UiTarget>> ScanOcrTargetsAsync(IntPtr hwnd, int aimX, int aimY, int radius = 420)
    {
        var list = new List<UiTarget>();
        var engine = LazyOcr.Value;
        if (engine == null) return list;
        try
        {
            var (sw, sh) = ScreenGrab.DesktopSize();
            int sx, sy, cw, ch;
            if (radius > 0)
            {
                sx = Math.Max(0, aimX - radius);
                sy = Math.Max(0, aimY - radius);
                cw = Math.Min(sw - sx, radius * 2);
                ch = Math.Min(sh - sy, radius * 2);
            }
            else if (hwnd != IntPtr.Zero && DwmGetWindowAttribute(hwnd, 9 /*EXTENDED_FRAME_BOUNDS*/, out Rect32 wr, Marshal.SizeOf<Rect32>()) == 0)
            {
                sx = Math.Clamp(wr.L, 0, sw - 2);
                sy = Math.Clamp(wr.T, 0, sh - 2);
                cw = Math.Clamp(wr.R - wr.L, 2, sw - sx);
                ch = Math.Clamp(wr.B - wr.T, 2, sh - sy);
            }
            else { sx = 0; sy = 0; cw = sw; ch = sh; }

            var (pixels, w, h, ox, oy) = ScreenGrab.CaptureRegionBgra(sx, sy, cw, ch);
            using var sbmp = new SoftwareBitmap(BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            sbmp.CopyFromBuffer(pixels.AsBuffer());
            var res = await engine.RecognizeAsync(sbmp);
            int id = 1000;
            foreach (var line in res.Lines)
            {
                if (string.IsNullOrWhiteSpace(line.Text) || line.Words.Count == 0) continue;
                // Add full line phrase and individual words for exact button matching
                double lMin = double.MaxValue, tMin = double.MaxValue, rMax = 0, bMax = 0;
                foreach (var wd in line.Words)
                {
                    var br = wd.BoundingRect;
                    lMin = Math.Min(lMin, br.X); tMin = Math.Min(tMin, br.Y);
                    rMax = Math.Max(rMax, br.X + br.Width); bMax = Math.Max(bMax, br.Y + br.Height);
                    int wl = ox + (int)Math.Round(br.X), wt = oy + (int)Math.Round(br.Y);
                    int wr2 = ox + (int)Math.Round(br.X + br.Width), wb = oy + (int)Math.Round(br.Y + br.Height);
                    int wcx = (wl + wr2) / 2, wcy = (wt + wb) / 2;
                    if (!ScreenGrab.IsPrivateAt(wcx, wcy) && wd.Text.Length >= 2)
                        list.Add(new UiTarget(id++, wd.Text, "OCR", wcx, wcy, wl, wt, wr2, wb, FromOcr: true));
                }
                if (line.Words.Count > 1 && line.Text.Length <= 48)
                {
                    int ll = ox + (int)Math.Round(lMin), lt = oy + (int)Math.Round(tMin);
                    int lr = ox + (int)Math.Round(rMax), lb = oy + (int)Math.Round(bMax);
                    int lcx = (ll + lr) / 2, lcy = (lt + lb) / 2;
                    if (!ScreenGrab.IsPrivateAt(lcx, lcy))
                        list.Add(new UiTarget(id++, line.Text.Trim(), "OCRLine", lcx, lcy, ll, lt, lr, lb, FromOcr: true));
                }
            }
        }
        catch { }
        return list;
    }

    static double ScoreMatch(string target, string candidate)
    {
        var t = Normalize(target);
        var c = Normalize(candidate);
        if (t == "" || c == "") return 0;
        if (c == t) return 1.0;
        if (c.StartsWith(t + " ") || c.EndsWith(" " + t) || c.Contains(" " + t + " ")) return 0.90;
        if (c.StartsWith(t)) return 0.85;
        if (c.Contains(t)) return 0.78;
        if (t.Contains(c) && c.Length >= 3) return 0.70;
        var tWords = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cWords = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tWords.Length == 0 || cWords.Length == 0) return 0;
        int hit = tWords.Count(tw => cWords.Any(cw => cw == tw || (tw.Length >= 4 && cw.StartsWith(tw))));
        double overlap = (double)hit / tWords.Length;
        return overlap >= 0.6 ? 0.62 * overlap : 0;
    }

    static string Normalize(string s) =>
        Regex.Replace(s.ToLowerInvariant().Trim(), @"[^a-z0-9\s]", " ").Trim();

    // Checked Click: verifies what's at (aimX, aimY), snaps to matching UIA/OCR target when off-aim, and flags risky real buttons
    public static async Task<ClickResolution> ResolveClickAsync(IntPtr hwnd, int aimX, int aimY, string target)
    {
        var (underName, underKind, underRect) = ElementAt(aimX, aimY);
        var cleanTarget = (target ?? "").Trim();
        int px = aimX, py = aimY;
        bool snapped = false;
        string matched = underName;

        // Already directly on top of the named target — no snap needed
        if (cleanTarget != "" && ScoreMatch(cleanTarget, underName) >= 0.82)
        {
            // Center on the control if it's a normal-sized button so edge clicks never miss
            if (!underRect.IsEmpty && underRect.Width > 8 && underRect.Width < 380 && underRect.Height < 120)
            {
                px = (int)Math.Round(underRect.Left + underRect.Width / 2);
                py = (int)Math.Round(underRect.Top + underRect.Height / 2);
            }
            bool riskyHit = IsRiskyLabel(underName);
            return new ClickResolution(px, py, false, underName, underName, riskyHit, riskyHit ? $"Real button under cursor is “{underName}”" : "");
        }

        bool matchedByName = false;
        List<UiTarget>? uiaTargets = null;

        if (cleanTarget != "")
        {
            bool riskyTarget = IsRiskyLabel(cleanTarget);
            double maxSnapDist = riskyTarget ? 60.0 : 480.0;

            uiaTargets = ScanWindowTargets(hwnd, maxCount: 90);
            UiTarget? best = PickBest(uiaTargets, cleanTarget, aimX, aimY, maxSnapDist);

            // If UIA didn't find a confident match, run fast local WinRT OCR around the aim point
            if (best == null)
            {
                var ocr = await ScanOcrTargetsAsync(hwnd, aimX, aimY, radius: riskyTarget ? 140 : 420);
                best = PickBest(ocr, cleanTarget, aimX, aimY, maxSnapDist);
            }

            if (best != null)
            {
                px = best.Cx;
                py = best.Cy;
                snapped = Math.Abs(px - aimX) > 6 || Math.Abs(py - aimY) > 6;
                matched = best.Name;
                matchedByName = true;
                (underName, underKind, _) = ElementAt(px, py);
                if (underName == "") underName = best.Name;
            }
        }

        // Small-icon fallback: if aim landed on a container/background, snap to the nearest small clickable UIA icon within 42px
        bool needsRefine = false;
        if (!matchedByName)
        {
            bool landedOnInteractive = underKind is "Button" or "Hyperlink" or "MenuItem" or "TabItem" or "CheckBox" or "RadioButton" or "Edit" or "ComboBox" or "SplitButton";
            if (!landedOnInteractive)
            {
                uiaTargets ??= ScanWindowTargets(hwnd, maxCount: 90);
                var nearIcon = uiaTargets
                    .Where(t => (t.R - t.L) <= 110 && (t.B - t.T) <= 84)
                    .Select(t => (t, d: double.Hypot(t.Cx - aimX, t.Cy - aimY)))
                    .Where(x => x.d <= 42)
                    .OrderBy(x => x.d)
                    .FirstOrDefault();
                if (nearIcon.t != null && !IsRiskyLabel(nearIcon.t.Name))
                {
                    px = nearIcon.t.Cx;
                    py = nearIcon.t.Cy;
                    snapped = nearIcon.d > 4;
                    matched = nearIcon.t.Name;
                    (underName, underKind, _) = ElementAt(px, py);
                }
                else if (cleanTarget != "")
                {
                    needsRefine = true; // unnamed web/SVG icon — trigger fast 2x gridded visual pinpoint
                }
            }
            else if (cleanTarget != "" && underName == "")
            {
                needsRefine = true;
            }
        }

        bool isRisky = IsRiskyLabel(underName) || (underName == "" && IsRiskyLabel(cleanTarget));
        var reason = isRisky ? $"About to click “{(underName != "" ? underName : cleanTarget)}”" : "";
        return new ClickResolution(px, py, snapped, matched, underName, isRisky, reason, needsRefine);
    }

    static UiTarget? PickBest(List<UiTarget> list, string target, int aimX, int aimY, double maxDist)
    {
        UiTarget? best = null;
        double bestScore = 0;
        foreach (var item in list)
        {
            double textScore = ScoreMatch(target, item.Name);
            if (textScore < 0.65) continue;
            double dist = double.Hypot(item.Cx - aimX, item.Cy - aimY);
            if (dist > maxDist && textScore < 0.99) continue; // exact unique match can snap slightly further unless risky
            if (dist > maxDist * 1.4) continue;
            // Combine text quality with proximity bonus (UIA slightly preferred over OCR)
            double proxBonus = Math.Max(0, 1.0 - dist / Math.Max(120, maxDist)) * 0.25;
            double uiaBonus = item.FromOcr ? 0 : 0.06;
            double total = textScore + proxBonus + uiaBonus;
            if (total > bestScore)
            {
                bestScore = total;
                best = item;
            }
        }
        return best;
    }
}
