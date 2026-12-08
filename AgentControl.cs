using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Interop;

namespace Island;

// Visual hands & eyes for controlling any Windows app (browsers, Electron, canvas, Spotify, WhatsApp, TradingView):
//  - Gemini's look_at_screen returns 0..1000 normalized screen coordinates (0,0 top-left -> 1000,1000 bottom-right)
//  - click_screen, scroll_screen, drag_screen convert 0..1000 -> physical pixels and send DPI-independent SendInput
//  - banking / password / incognito windows (ScreenGrab.IsPrivateAt) and Island's own windows are strictly off-limits
public partial class MainWindow
{
    static JsonObject OptTool(string name, string desc, string[] req, params (string n, string type, string d)[] ps)
    {
        var f = new JsonObject { ["name"] = name, ["description"] = desc };
        if (ps.Length > 0)
        {
            var props = new JsonObject();
            foreach (var p in ps) props[p.n] = new JsonObject { ["type"] = p.type, ["description"] = p.d };
            var prm = new JsonObject { ["type"] = "object", ["properties"] = props };
            if (req.Length > 0) prm["required"] = new JsonArray(req.Select(r => (JsonNode)r).ToArray());
            f["parameters"] = prm;
        }
        return f;
    }

    static IEnumerable<JsonObject> AgentTools() =>
    [
        OptTool("click_screen",
            "Click anywhere on the screen using 0..1000 normalized coordinates from look_at_screen (0,0 = top-left, 1000,1000 = bottom-right). Works in every app, browser, canvas, Electron app, or website.",
            ["x", "y"],
            ("x", "number", "horizontal position 0..1000"),
            ("y", "number", "vertical position 0..1000"),
            ("button", "string", "left (default), double, right, or middle"),
            ("window", "string", "optional app or window name to bring to front first")),
        OptTool("scroll_screen",
            "Scroll the mouse wheel in the active window (or at 0..1000 screen coordinates x,y).",
            ["direction"],
            ("direction", "string", "down, up, left, or right"),
            ("amount", "number", "wheel notches 1..20, default 5"),
            ("x", "number", "optional 0..1000 x to hover before scrolling"),
            ("y", "number", "optional 0..1000 y to hover before scrolling")),
        OptTool("drag_screen",
            "Drag the mouse smoothly from (x1,y1) to (x2,y2) in 0..1000 screen coordinates (sliders, timelines, drag-and-drop).",
            ["x1", "y1", "x2", "y2"],
            ("x1", "number", "start x 0..1000"), ("y1", "number", "start y 0..1000"),
            ("x2", "number", "end x 0..1000"), ("y2", "number", "end y 0..1000")),
        OptTool("read_window_text",
            "Read the visible text, labels, and field values inside an open app window without taking a screenshot.",
            [],
            ("window", "string", "app or window name, or empty for the active window")),
        OptTool("wait_seconds",
            "Wait briefly (1..10 seconds) for an app, page, or animation to finish loading before clicking or reading.",
            ["seconds"],
            ("seconds", "number", "seconds to wait, 1..10")),
        OptTool("watch_until",
            "Run a background screen/window watcher loop until an endpoint text, number threshold, or visual condition triggers. Can optionally repeat an action every cycle while waiting (e.g. clicking Next/Refresh) AND/OR run a final action once triggered.",
            ["goal"],
            ("goal", "string", "short label shown on the island pill, e.g. 'NIFTY >= 24500' or 'Click Next until Finish'"),
            ("window", "string", "optional app or window name to watch (empty = active window)"),
            ("contains_text", "string", "trigger when window text contains this phrase (fast, 0 API cost)"),
            ("number_op", "string", "optional numeric comparison: >=, <=, >, <, or =="),
            ("number_value", "number", "target endpoint number to trigger on (e.g. 24500 or 100)"),
            ("near_label", "string", "optional label near the number in the window (e.g. 'NIFTY', 'Price', 'Progress')"),
            ("visual_condition", "string", "optional visual screen condition checked by AI screenshot when app text isn't readable (e.g. 'Submit button turns green' or 'chart price >= 24500')"),
            ("while_waiting_tool", "string", "optional tool to repeat every cycle until triggered (e.g. click_screen, click_control, scroll_screen, press_keys)"),
            ("while_waiting_args", "string", "JSON object of args for while_waiting_tool, e.g. {\"x\":520,\"y\":610}"),
            ("then_tool", "string", "optional tool to run once the endpoint triggers (e.g. click_screen, click_control, press_keys, phone_ring, send_to_phone)"),
            ("then_args", "string", "JSON object of args for then_tool; for click_screen with visual_condition, omit x/y to click the target spotted by Vision"),
            ("interval_seconds", "number", "seconds between checks (default 3 for text/number, min 8 for visual_condition)"),
            ("max_minutes", "number", "auto-stop timeout in minutes, default 30 (max 180)")),
        OptTool("stop_watching", "Stop the active background watch_until loop immediately.", []),
        OptTool("watch_status", "Check whether a background watch_until loop is running and its latest check status.", []),
    ];

    async Task<string?> ExecAgent(string name, JsonObject a)
    {
        string S(string k) => a[k]?.ToString() ?? "";
        double D(string k, double def = 0) => a[k] != null && double.TryParse(a[k]!.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : def;
        switch (name)
        {
            case "click_screen":
            {
                var win = S("window").Trim();
                if (win != "")
                {
                    var w = FindWin(win);
                    if (w != null) { Front(w.H); await Task.Delay(140); }
                }
                else if (GetForegroundWindow() == _hwnd && _prevFg != IntPtr.Zero)
                {
                    Front(_prevFg); await Task.Delay(100);
                }
                var (px, py) = NormToPhysical(D("x"), D("y"));
                var block = CheckTargetPoint(px, py);
                if (block != null) return block;
                var btn = S("button").Trim().ToLowerInvariant();
                if (btn == "") btn = "left";
                await MouseClickPhysical(px, py, btn);
                return $"Clicked ({D("x"):0}, {D("y"):0})" + (btn != "left" ? $" [{btn}]" : "");
            }
            case "scroll_screen":
            {
                if (GetForegroundWindow() == _hwnd && _prevFg != IntPtr.Zero) { Front(_prevFg); await Task.Delay(100); }
                if (a["x"] != null && a["y"] != null)
                {
                    var (px, py) = NormToPhysical(D("x"), D("y"));
                    var block = CheckTargetPoint(px, py);
                    if (block != null) return block;
                    MoveMousePhysical(px, py);
                    await Task.Delay(40);
                }
                var dir = S("direction").Trim().ToLowerInvariant();
                int notches = Math.Clamp((int)Math.Round(D("amount", 5)), 1, 20);
                bool horiz = dir is "left" or "right";
                int delta = (dir is "up" or "right" ? 120 : -120) * notches;
                if (horiz && dir == "left") delta = -120 * notches;
                SendMouse(horiz ? 0x01000u /*HWHEEL*/ : 0x0800u /*WHEEL*/, 0, 0, unchecked((uint)delta));
                return $"Scrolled {dir} ({notches})";
            }
            case "drag_screen":
            {
                if (GetForegroundWindow() == _hwnd && _prevFg != IntPtr.Zero) { Front(_prevFg); await Task.Delay(100); }
                var (x1, y1) = NormToPhysical(D("x1"), D("y1"));
                var (x2, y2) = NormToPhysical(D("x2"), D("y2"));
                var block = CheckTargetPoint(x1, y1) ?? CheckTargetPoint(x2, y2);
                if (block != null) return block;
                MoveMousePhysical(x1, y1);
                await Task.Delay(40);
                SendMouseAbs(0x0002u /*LEFTDOWN*/, x1, y1);
                for (int i = 1; i <= 8; i++)
                {
                    await Task.Delay(18);
                    MoveMousePhysical(x1 + (x2 - x1) * i / 8, y1 + (y2 - y1) * i / 8);
                }
                await Task.Delay(30);
                SendMouseAbs(0x0004u /*LEFTUP*/, x2, y2);
                return $"Dragged ({D("x1"):0},{D("y1"):0}) -> ({D("x2"):0},{D("y2"):0})";
            }
            case "read_window_text":
            {
                var q = S("window").Trim();
                IntPtr h;
                string title;
                if (q == "" || q.Equals("active", StringComparison.OrdinalIgnoreCase) || q.Equals("current", StringComparison.OrdinalIgnoreCase))
                {
                    h = GetForegroundWindow();
                    if (h == _hwnd) h = _prevFg;
                    if (h == IntPtr.Zero) return "No active window.";
                    var (p, t) = ActiveApp();
                    if (ScreenGrab.IsPrivate(t, p)) return "Blocked: private or banking window.";
                    title = $"{p}: {t}";
                }
                else
                {
                    var w = FindWin(q);
                    if (w == null) return $"No open window matching “{q}”.";
                    if (ScreenGrab.IsPrivate(w.Title, w.Proc)) return "Blocked: private or banking window.";
                    h = w.H; title = $"{w.Proc}: {w.Title}";
                }
                return await Task.Run(() => ReadWindowContent(h, title));
            }
            case "wait_seconds":
            {
                var s = Math.Clamp(D("seconds", 2), 0.5, 10);
                await Task.Delay((int)(s * 1000));
                return $"Waited {s:0.#}s";
            }
            case "watch_until": return StartWatchUntil(a);
            case "stop_watching": return StopWatching();
            case "watch_status": return WatchStatusText();
        }
        return null;
    }

    // ---------- physical mouse helpers (DPI-safe across 100% / 125% / 150% / 200% scaling) ----------
    [DllImport("user32.dll")] static extern bool SetPhysicalCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPhysicalPoint(PtVal p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct PtVal { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MouseIn { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct MInput { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public MouseIn Mouse; }
    [DllImport("user32.dll", EntryPoint = "SendInput")] static extern uint SendMouseInput(uint n, MInput[] inputs, int size);

    static (int px, int py) NormToPhysical(double nx, double ny)
    {
        var (sw, sh) = ScreenGrab.DesktopSize();
        // if caller accidentally passed raw pixel coords > 1000 on a high-res screen, clamp sensibly
        int px = (int)Math.Round(Math.Clamp(nx, 0, 1000) / 1000.0 * (sw - 1));
        int py = (int)Math.Round(Math.Clamp(ny, 0, 1000) / 1000.0 * (sh - 1));
        return (px, py);
    }

    string? CheckTargetPoint(int px, int py)
    {
        if (ScreenGrab.IsPrivateAt(px, py)) return "Blocked: won't click inside a private, password, or banking window.";
        var hit = WindowFromPhysicalPoint(new PtVal { X = px, Y = py });
        var root = hit == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hit, 2 /*GA_ROOT*/);
        if (root != IntPtr.Zero)
        {
            if (root == _hwnd) return "That point is on Island itself.";
            if (_pop != null && root == new WindowInteropHelper(_pop).Handle) return "That point is on Island's chat window.";
            if (_webWin != null && root == new WindowInteropHelper(_webWin).Handle) return "That point is on Island's web panel.";
            if (_canvasBar != null && root == new WindowInteropHelper(_canvasBar).Handle) return "That point is on Island's canvas toolbar.";
        }
        return null;
    }

    static void MoveMousePhysical(int px, int py)
    {
        SetPhysicalCursorPos(px, py);
        SendMouseAbs(0x0001u /*MOVE*/, px, py);
    }

    static void SendMouseAbs(uint flags, int px, int py)
    {
        var (sw, sh) = ScreenGrab.DesktopSize();
        int ax = (int)Math.Round(px * 65535.0 / Math.Max(1, sw - 1));
        int ay = (int)Math.Round(py * 65535.0 / Math.Max(1, sh - 1));
        SendMouse(flags | 0x8000u /*ABSOLUTE*/, ax, ay, 0);
    }

    static void SendMouse(uint flags, int dx, int dy, uint data)
    {
        var inp = new[] { new MInput { Type = 0, Mouse = new MouseIn { Dx = dx, Dy = dy, Data = data, Flags = flags } } };
        SendMouseInput(1, inp, Marshal.SizeOf<MInput>());
    }

    static async Task MouseClickPhysical(int px, int py, string button)
    {
        MoveMousePhysical(px, py);
        await Task.Delay(35);
        var (down, up) = button switch
        {
            "right" => (0x0008u, 0x0010u),
            "middle" => (0x0020u, 0x0040u),
            _ => (0x0002u, 0x0004u)
        };
        int count = button == "double" ? 2 : 1;
        for (int i = 0; i < count; i++)
        {
            if (i > 0) await Task.Delay(55);
            SendMouseAbs(down, px, py);
            SendMouseAbs(up, px, py);
        }
    }

    static string ReadWindowContent(IntPtr h, string header)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[{header}]");
        try
        {
            var root = AutomationElement.FromHandle(h);
            if (root.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            {
                var doc = ((TextPattern)tp).DocumentRange.GetText(5000).Trim();
                if (doc != "") sb.AppendLine(doc);
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (AutomationElement el in root.FindAll(TreeScope.Descendants, Condition.TrueCondition))
            {
                if (sb.Length > 5800) break;
                try
                {
                    if (el.Current.IsOffscreen) continue;
                    var name = el.Current.Name?.Trim() ?? "";
                    string val = "";
                    if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vp)) val = ((ValuePattern)vp).Current.Value?.Trim() ?? "";
                    var line = val != "" && val != name ? (name != "" ? $"{name}: {val}" : val) : name;
                    if (line.Length > 1 && seen.Add(line)) sb.AppendLine(Trim(line, 240));
                }
                catch { }
            }
        }
        catch (Exception ex) { sb.AppendLine("(couldn't inspect all elements: " + ex.Message + ")"); }
        return Trim(sb.ToString().Trim(), 6000);
    }

    // ================= Background Screen Watcher & Loop (watch_until) =================
    CancellationTokenSource? _watchCts;
    string _watchGoal = "", _watchLast = "";
    int _watchChecks;
    DateTime _watchStarted;

    static readonly HashSet<string> DisallowedWatchTools = ["power", "run_command", "recycle_file", "phone_call", "watch_until"];

    string StartWatchUntil(JsonObject a)
    {
        string S(string k) => a[k]?.ToString()?.Trim() ?? "";
        double D(string k, double def = 0) => a[k] != null && double.TryParse(a[k]!.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : def;

        var goal = S("goal");
        var win = S("window");
        var contains = S("contains_text");
        var numOp = S("number_op");
        bool hasNum = numOp is ">=" or "<=" or ">" or "<" or "==" or "=" && a["number_value"] != null;
        double numTarget = D("number_value");
        var nearLabel = S("near_label");
        var visual = S("visual_condition");
        var loopTool = S("while_waiting_tool");
        var loopArgs = ParseArgsJson(S("while_waiting_args"));
        var thenTool = S("then_tool");
        var thenArgs = ParseArgsJson(S("then_args"));

        if (contains == "" && !hasNum && visual == "")
            return "Specify at least one trigger condition: contains_text, number_op + number_value, or visual_condition.";
        if (DisallowedWatchTools.Contains(loopTool) || DisallowedWatchTools.Contains(thenTool))
            return "Blocked: power, terminal, file-delete, and phone_call cannot run unattended inside a background loop.";

        double minSec = visual != "" ? 8 : 2;
        double intervalSec = Math.Clamp(D("interval_seconds", visual != "" ? 10 : 3), minSec, 120);
        double maxMin = Math.Clamp(D("max_minutes", 30), 1, 180);

        StopWatching(silent: true);
        var cts = _watchCts = new CancellationTokenSource();
        _watchGoal = goal != "" ? goal : (contains != "" ? $"“{contains}”" : hasNum ? $"{nearLabel} {numOp} {numTarget}".Trim() : visual);
        _watchLast = "starting…";
        _watchChecks = 0;
        _watchStarted = DateTime.Now;
        SetWatchLine($"\uD83D\uDC41 {Trim(_watchGoal, 28)}");
        ShowToast($"Watching: {Trim(_watchGoal, 36)}", System.Windows.Media.Colors.White);

        _ = Task.Run(() => WatchLoopAsync(cts.Token, _watchGoal, win, contains, hasNum, numOp, numTarget, nearLabel, visual,
                                           loopTool, loopArgs, thenTool, thenArgs, intervalSec, maxMin));
        return $"Watching in background for “{_watchGoal}” (every {intervalSec:0.#}s, up to {maxMin:0} min). Say 'stop watching' anytime to cancel.";
    }

    string StopWatching(bool silent = false)
    {
        if (_watchCts == null) return "No background watcher is running.";
        _watchCts.Cancel();
        _watchCts = null;
        var old = _watchGoal;
        _watchGoal = "";
        Dispatcher.InvokeAsync(() =>
        {
            SetWatchLine(null);
            if (!silent) ShowToast("Stopped watching", System.Windows.Media.Colors.White);
        });
        return $"Stopped watching “{old}”.";
    }

    string WatchStatusText() =>
        _watchCts == null
            ? "No background watcher is running."
            : $"Watching “{_watchGoal}” · {_watchChecks} checks over {(int)(DateTime.Now - _watchStarted).TotalSeconds}s · last: {_watchLast}";

    static JsonObject ParseArgsJson(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try { return JsonNode.Parse(raw)?.AsObject() ?? []; } catch { return []; }
    }

    async Task WatchLoopAsync(CancellationToken ct, string goal, string win, string contains, bool hasNum, string numOp, double numTarget,
                              string nearLabel, string visual, string loopTool, JsonObject loopArgs, string thenTool, JsonObject thenArgs,
                              double intervalSec, double maxMin)
    {
        var deadline = DateTime.Now.AddMinutes(maxMin);
        try
        {
            while (!ct.IsCancellationRequested && DateTime.Now < deadline)
            {
                _watchChecks++;
                string? matchedDetail = null;
                (double x, double y)? spottedPt = null;

                // 1) Fast 0-token window text / number check
                if (contains != "" || hasNum)
                {
                    var text = await Dispatcher.InvokeAsync(() => GrabWatchWindowText(win));
                    if (text.StartsWith("Blocked:")) { _watchLast = text; }
                    else if (text != "")
                    {
                        if (contains != "" && text.Contains(contains, StringComparison.OrdinalIgnoreCase))
                            matchedDetail = $"Found “{contains}”";
                        else if (hasNum && EvalNumberCondition(text, nearLabel, numOp, numTarget, out double seenVal, out bool foundAny))
                            matchedDetail = $"{(nearLabel != "" ? nearLabel + " " : "")}{seenVal:0.##} {numOp} {numTarget}";
                        else if (hasNum && EvalNumberProbe(text, nearLabel, out double curVal))
                            _watchLast = $"current value {curVal:0.##} (waiting for {numOp} {numTarget})";
                        else
                            _watchLast = "not yet";
                    }
                }

                // 2) Visual AI check (charts, canvas, custom web buttons)
                // Prefer Gemini Decision 1 (0 output tokens, calibrated yes/no probability); fall back to Vision if unavailable.
                if (matchedDetail == null && visual != "" && _ai.Key != "" && _ai.AiEnabled)
                {
                    try
                    {
                        var jpg = ScreenGrab.Jpeg(1280, 58);
                        var (decOk, prob, conf) = await Gemini.DecideYesNo(
                            _ai.Key,
                            Gemini.DecisionImageInput(jpg),
                            $"Is the following visual condition currently TRUE on this desktop screenshot: \"{visual}\"?");

                        if (decOk)
                        {
                            _watchLast = $"Decision 1: {prob:P0} (conf {conf:P0})";
                            if (prob >= 0.78 && conf >= 0.55)
                            {
                                matchedDetail = $"{visual} ({prob:P0} match)";
                                // Only spend a Vision call if then_tool=click_screen needs (x,y) coordinates
                                if (thenTool == "click_screen" && (thenArgs["x"] == null || thenArgs["y"] == null))
                                {
                                    var locate = await Gemini.Vision(_ai.Key, _ai.TextModel, jpg,
                                        $"Find the exact center of the element for \"{visual}\" and reply with COORDS(x,y) in 0..1000.", light: true);
                                    var cm = System.Text.RegularExpressions.Regex.Match(locate, @"COORDS\s*\(\s*(\d+(?:\.\d+)?)\s*,\s*(\d+(?:\.\d+)?)\s*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                                    if (!cm.Success) cm = System.Text.RegularExpressions.Regex.Match(locate, @"\(\s*(\d{1,4})\s*,\s*(\d{1,4})\s*\)");
                                    if (cm.Success &&
                                        double.TryParse(cm.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var vx) &&
                                        double.TryParse(cm.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var vy))
                                        spottedPt = (vx, vy);
                                }
                            }
                        }
                        else
                        {
                            var prompt = "Check ONLY whether this condition is TRUE right now on the screen: \"" + visual + "\". " +
                                         "Start your answer with exact word YES or NO. If YES and there is a button/element to click, include COORDS(x,y) in 0..1000.";
                            var ans = await Gemini.Vision(_ai.Key, _ai.TextModel, jpg, prompt, light: true);
                            _watchLast = Trim(ans.Replace('\n', ' '), 60);
                            if (System.Text.RegularExpressions.Regex.IsMatch(ans.TrimStart(), @"^YES\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                            {
                                matchedDetail = Trim(ans.Replace('\n', ' '), 80);
                                var cm = System.Text.RegularExpressions.Regex.Match(ans, @"COORDS\s*\(\s*(\d+(?:\.\d+)?)\s*,\s*(\d+(?:\.\d+)?)\s*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                                if (!cm.Success) cm = System.Text.RegularExpressions.Regex.Match(ans, @"\(\s*(\d{1,4})\s*,\s*(\d{1,4})\s*\)");
                                if (cm.Success &&
                                    double.TryParse(cm.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var vx) &&
                                    double.TryParse(cm.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var vy))
                                    spottedPt = (vx, vy);
                            }
                        }
                    }
                    catch (Exception ex) { _watchLast = "vision error: " + Short(ex.Message); }
                }

                // 3) Endpoint triggered -> run then_tool + notify user + stop loop
                if (matchedDetail != null)
                {
                    string actRes = "";
                    if (thenTool != "")
                    {
                        var args = thenArgs.DeepClone().AsObject();
                        if (thenTool == "click_screen" && spottedPt is var (sx, sy) && (args["x"] == null || args["y"] == null))
                        {
                            args["x"] = sx; args["y"] = sy;
                        }
                        actRes = await Dispatcher.InvokeAsync(() => Gate(thenTool, args, fromRoutine: true)).Task.Unwrap();
                    }
                    await Dispatcher.InvokeAsync(() =>
                    {
                        _watchCts = null; _watchGoal = "";
                        SetWatchLine(null);
                        var body = matchedDetail + (actRes != "" ? $" · {Short(actRes)}" : "");
                        ShowNotification("Endpoint triggered", goal, body, "\uE73E", urgent: true);
                        LogAction($"Watch triggered: {goal}", body);
                        if (_live != null && !_live.Paused)
                            _ = _live.SendText($"[System note: the user's background watcher '{goal}' just triggered ({body}). Tell the user briefly!]");
                    });
                    return;
                }

                // 4) Not triggered yet -> run optional repeat action (e.g. clicking Next / scrolling)
                if (loopTool != "" && !ct.IsCancellationRequested)
                {
                    var r = await Dispatcher.InvokeAsync(() => Gate(loopTool, loopArgs.DeepClone().AsObject(), fromRoutine: true)).Task.Unwrap();
                    _watchLast = Short(r);
                }

                await Task.Delay((int)(intervalSec * 1000), ct);
            }

            if (!ct.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    _watchCts = null; _watchGoal = "";
                    SetWatchLine(null);
                    ShowNotification("Watcher timed out", goal, $"Stopped after {maxMin:0} min without triggering.", "\uE916", urgent: true);
                });
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _watchCts = null; _watchGoal = "";
                SetWatchLine(null);
                LogAction($"Watcher error: {goal}", Short(ex.Message));
            });
        }
    }

    string GrabWatchWindowText(string win)
    {
        IntPtr h;
        if (win == "")
        {
            var (p, t) = ActiveApp();
            if (ScreenGrab.IsPrivate(t, p)) return "Blocked: private window";
            h = GetForegroundWindow();
            if (h == _hwnd) h = _prevFg;
            if (h == IntPtr.Zero) return "";
        }
        else
        {
            var w = FindWin(win);
            if (w == null) return "";
            if (ScreenGrab.IsPrivate(w.Title, w.Proc)) return "Blocked: private window";
            h = w.H;
        }
        return ReadWindowContent(h, win);
    }

    static bool EvalNumberProbe(string text, string nearLabel, out double val)
    {
        val = 0;
        string slice = text;
        if (nearLabel != "")
        {
            int idx = text.IndexOf(nearLabel, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            slice = text.Substring(idx, Math.Min(160, text.Length - idx));
        }
        var m = System.Text.RegularExpressions.Regex.Match(slice, @"-?\d{1,3}(?:,\d{2,3})+(?:\.\d+)?|-?\d+(?:\.\d+)?");
        return m.Success && double.TryParse(m.Value.Replace(",", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val);
    }

    static bool EvalNumberCondition(string text, string nearLabel, string op, double target, out double matched, out bool any)
    {
        matched = 0; any = false;
        string slice = text;
        if (nearLabel != "")
        {
            int idx = text.IndexOf(nearLabel, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            slice = text.Substring(idx, Math.Min(180, text.Length - idx));
        }
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(slice, @"-?\d{1,3}(?:,\d{2,3})+(?:\.\d+)?|-?\d+(?:\.\d+)?"))
        {
            if (!double.TryParse(m.Value.Replace(",", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v)) continue;
            any = true;
            bool ok = op switch { ">=" => v >= target, "<=" => v <= target, ">" => v > target, "<" => v < target, _ => Math.Abs(v - target) < 0.0001 };
            if (ok) { matched = v; return true; }
            if (nearLabel != "") break; // when anchored to a label, compare the first number right after that label
        }
        return false;
    }
}
