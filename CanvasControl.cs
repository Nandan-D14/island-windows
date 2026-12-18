using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island;

// Screen Canvas controller: Gemini vector drawing tools, user drawing -> Gemini Live/Chat sync,
// global Ctrl+Shift+D shortcut, and overlay/toolbar lifecycle.
public partial class MainWindow
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    const int CanvasHotkeyId = 0x4953; // "IS"
    const int ScreenToWidgetHotkeyId = 0x4954; // "IT"
    const uint MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
    const uint VK_D = 0x44;
    const uint VK_W = 0x57;

    CanvasOverlayWindow? _canvasWin;
    CanvasToolbarWindow? _canvasBar;
    bool _canvasAttachNext;
    DateTime _lastStrokeFrame;

    bool CanvasHasUserInk => _canvasWin?.HasUserInk == true;

    void InitCanvas()
    {
        if (_hwnd != IntPtr.Zero)
        {
            RegisterHotKey(_hwnd, CanvasHotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_D);
            RegisterHotKey(_hwnd, ScreenToWidgetHotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_W);
            HwndSource.FromHwnd(_hwnd)?.AddHook(CanvasWndProc);
        }
        Dispatcher.BeginInvoke(() => _ = RestorePinnedWidgetsAsync());
        InitAgentGuard();
        Closed += (_, _) => DisposeCanvas();
    }

    void DisposeCanvas()
    {
        if (_hwnd != IntPtr.Zero)
        {
            try { UnregisterHotKey(_hwnd, CanvasHotkeyId); } catch { }
            try { UnregisterHotKey(_hwnd, ScreenToWidgetHotkeyId); } catch { }
        }
        StopCloudAgent(silent: true, resetSandbox: false);
        DisposeAgentGuard();
        CloseCanvas();
        CloseOpenUiStage();
    }

    IntPtr CanvasWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 /*WM_HOTKEY*/)
        {
            int id = wParam.ToInt32();
            if (id == CanvasHotkeyId)
            {
                Dispatcher.BeginInvoke(ToggleCanvasDraw);
                handled = true;
            }
            else if (id == ScreenToWidgetHotkeyId)
            {
                Dispatcher.BeginInvoke(StartScreenToWidget);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    void OnCanvasToggle(object s, RoutedEventArgs e) => ToggleCanvasDraw();

    void ToggleCanvasDraw()
    {
        if (_canvasWin == null)
        {
            OpenCanvas(drawMode: true);
            ShowToast("\uEE56 Screen canvas · draw anywhere (Esc for click-through)", Color.FromRgb(0x32, 0xAD, 0xE6));
            return;
        }
        if (_canvasWin.IsDrawMode)
        {
            if (!_canvasWin.HasAnyInk) CloseCanvas();
            else SetCanvasDrawMode(false);
        }
        else
        {
            SetCanvasDrawMode(true);
        }
    }

    void OpenCanvas(bool drawMode)
    {
        if (_canvasWin == null)
        {
            _canvasWin = new CanvasOverlayWindow();
            _canvasWin.StrokeCompleted += OnCanvasStrokeCompleted;
            _canvasWin.EscapePressed += () =>
            {
                if (_canvasWin == null) return;
                if (_canvasWin.IsDrawMode)
                {
                    if (!_canvasWin.HasAnyInk) CloseCanvas();
                    else SetCanvasDrawMode(false);
                }
            };
            _canvasWin.ContentChanged += UpdateCanvasButtonState;
            _canvasWin.Show();
        }

        if (_canvasBar == null)
        {
            _canvasBar = new CanvasToolbarWindow { Owner = _canvasWin };
            _canvasBar.ToggleDrawMode += () => SetCanvasDrawMode(!(_canvasWin?.IsDrawMode ?? false));
            _canvasBar.ToolPicked += t =>
            {
                if (_canvasWin == null) return;
                _canvasWin.Tool = t;
                if (!_canvasWin.IsDrawMode) SetCanvasDrawMode(true);
                else _canvasWin.Cursor = t == CanvasTool.Eraser ? System.Windows.Input.Cursors.Cross : System.Windows.Input.Cursors.Pen;
            };
            _canvasBar.ColorPicked += c =>
            {
                if (_canvasWin == null) return;
                _canvasWin.StrokeColor = c;
                if (!_canvasWin.IsDrawMode) SetCanvasDrawMode(true);
            };
            _canvasBar.ToggleDim += () =>
            {
                if (_canvasWin == null) return;
                _canvasWin.SetDimBackdrop(!_canvasWin.DimBackdrop);
                _canvasBar?.SyncState(_canvasWin.IsDrawMode, _canvasWin.DimBackdrop);
            };
            _canvasBar.UndoClicked += () => _canvasWin?.UndoLast();
            _canvasBar.ClearClicked += () => _canvasWin?.Clear("all");
            _canvasBar.AskChatClicked += OnCanvasAskChat;
            _canvasBar.TalkClicked += OnCanvasTalk;
            _canvasBar.CloseClicked += CloseCanvas;
            _canvasBar.Show();
        }

        SetCanvasDrawMode(drawMode);
        UpdateCanvasButtonState();
    }

    void SetCanvasDrawMode(bool draw)
    {
        if (_canvasWin == null) return;
        _canvasWin.SetDrawMode(draw);
        _canvasBar?.SyncState(draw, _canvasWin.DimBackdrop);
        if (_canvasBar != null) _canvasBar.Topmost = true;
        UpdateCanvasButtonState();
    }

    void CloseCanvas()
    {
        var w = _canvasWin; _canvasWin = null;
        var b = _canvasBar; _canvasBar = null;
        _canvasAttachNext = false;
        try { b?.Close(); } catch { }
        try { w?.Close(); } catch { }
        UpdateCanvasButtonState();
    }

    void UpdateCanvasButtonState()
    {
        bool open = _canvasWin != null;
        bool draw = _canvasWin?.IsDrawMode == true;
        if (CanvasBtn != null)
            CanvasBtn.Foreground = draw ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58))
                                 : open ? new SolidColorBrush(Color.FromRgb(0x32, 0xAD, 0xE6))
                                 : Brushes.White;
    }

    // Push a fresh screen+canvas JPEG frame immediately when the user finishes a stroke during Live voice
    async void OnCanvasStrokeCompleted()
    {
        if (_live is not { Paused: false } live) return;
        if ((DateTime.Now - _lastStrokeFrame).TotalMilliseconds < 250) return;
        _lastStrokeFrame = DateTime.Now;
        try
        {
            var jpg = await Task.Run(() => ScreenGrab.Jpeg());
            await live.SendFrame(jpg);
            live.LastActivity = DateTime.Now;
        }
        catch { }
    }

    void OnCanvasAskChat()
    {
        if (_canvasWin != null && _canvasWin.IsDrawMode) SetCanvasDrawMode(false);
        _canvasAttachNext = true;
        AiInput.Tag = "Ask about your drawing…";
        if (_pop != null)
        {
            _pop.Show();
            _pop.Activate();
            FocusInput(AiInput);
        }
        else
        {
            _hover = true;
            TabAi.IsChecked = true;
            Refresh();
            FocusInput(AiInput);
        }
    }

    async void OnCanvasTalk()
    {
        if (_live == null)
        {
            await ToggleVoice();
            await Task.Delay(350);
        }
        if (_live != null && !_sharing)
            SetSharing(true);
        if (_live != null)
            OnCanvasStrokeCompleted();
    }

    // ================= Gemini tool declarations =================
    static IEnumerable<JsonObject> CanvasTools()
    {
        var pointSchema = new JsonObject
        {
            ["type"] = "array",
            ["items"] = new JsonObject { ["type"] = "number" }
        };
        var elementProps = new JsonObject
        {
            ["type"] = new JsonObject { ["type"] = "string", ["description"] = "arrow, circle, ellipse, rect, highlight, line, path, text, or step" },
            ["x"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 horizontal coordinate (center for circle/ellipse/step, top-left for rect/text)" },
            ["y"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 vertical coordinate (center for circle/ellipse/step, top-left for rect/text)" },
            ["x1"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 start x for arrow/line" },
            ["y1"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 start y for arrow/line" },
            ["x2"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 end x for arrow/line" },
            ["y2"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 end y for arrow/line" },
            ["w"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 width for rect/highlight" },
            ["h"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 height for rect/highlight" },
            ["r"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 radius for circle" },
            ["rx"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 horizontal radius for ellipse" },
            ["ry"] = new JsonObject { ["type"] = "number", ["description"] = "0..1000 vertical radius for ellipse" },
            ["points"] = new JsonObject { ["type"] = "array", ["items"] = pointSchema, ["description"] = "list of [x, y] pairs in 0..1000 for path/freehand" },
            ["text"] = new JsonObject { ["type"] = "string", ["description"] = "short text for text/callout or step caption" },
            ["label"] = new JsonObject { ["type"] = "string", ["description"] = "optional short label pill attached to arrow/circle/rect" },
            ["number"] = new JsonObject { ["type"] = "integer", ["description"] = "step badge number (1, 2, 3...) for type='step'" },
            ["color"] = new JsonObject { ["type"] = "string", ["description"] = "red, yellow, cyan, green, orange, purple, pink, white, or hex like #32ADE6" },
            ["stroke"] = new JsonObject { ["type"] = "number", ["description"] = "stroke thickness in px (default 3.5)" },
            ["fill"] = new JsonObject { ["type"] = "boolean", ["description"] = "translucent fill for circle/rect/closed path (default true)" },
            ["dashed"] = new JsonObject { ["type"] = "boolean", ["description"] = "dashed line for type='line'" },
            ["closed"] = new JsonObject { ["type"] = "boolean", ["description"] = "close polygon for type='path'" },
            ["size"] = new JsonObject { ["type"] = "number", ["description"] = "font size for type='text' (default 14)" }
        };

        var drawTool = new JsonObject
        {
            ["name"] = "canvas_draw",
            ["description"] = "Draw one or more vector annotations or diagrams on a transparent overlay across the user's screen (0..1000 normalized coordinates: 0,0 top-left to 1000,1000 bottom-right). Batch all shapes/labels for an explanation into one call. Opens the click-through overlay automatically.",
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["elements"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "Array of drawing primitives to render on the transparent screen canvas.",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = elementProps,
                            ["required"] = new JsonArray("type")
                        }
                    },
                    ["clear_first"] = new JsonObject { ["type"] = "boolean", ["description"] = "If true, clears Gemini's previous drawings before drawing new ones (keeps user's strokes)." },
                    ["fade_seconds"] = new JsonObject { ["type"] = "number", ["description"] = "Optional auto-fade timeout in seconds (0 = stay until cleared)." }
                },
                ["required"] = new JsonArray("elements")
            }
        };

        return
        [
            drawTool,
            OptTool("canvas_clear",
                "Clear drawings from the transparent screen canvas.",
                [],
                ("who", "string", "all (default), gemini, or user")),
            OptTool("canvas_mode",
                "Open, close, or switch the transparent screen canvas mode.",
                ["mode"],
                ("mode", "string", "draw (let user sketch on screen), passthrough (keep drawings visible while clicking apps underneath), or close (hide and clear)"))
        ];
    }

    // ================= Tool execution =================
    Task<string?> ExecCanvas(string name, JsonObject a)
    {
        switch (name)
        {
            case "canvas_draw":
            {
                JsonArray? arr = a["elements"] as JsonArray;
                if (arr == null && a["elements"] != null)
                {
                    try { arr = JsonNode.Parse(a["elements"]!.ToString()) as JsonArray; } catch { }
                }
                if (arr == null || arr.Count == 0)
                    return Task.FromResult<string?>("No drawing elements provided.");

                bool clearFirst = a["clear_first"] != null && bool.TryParse(a["clear_first"]!.ToString(), out var cf) && cf;
                double fade = a["fade_seconds"] != null && double.TryParse(a["fade_seconds"]!.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var fs) ? fs : 0;

                bool keepDraw = _canvasWin?.IsDrawMode == true;
                OpenCanvas(drawMode: keepDraw);
                var batch = _canvasWin!.DrawGeminiElements(arr, clearFirst, fade);
                if (batch.Count > 0)
                    _pendingUndo = () => Dispatcher.Invoke(() => _canvasWin?.RemoveBatch(batch));

                return Task.FromResult<string?>($"Drew {batch.Count} element(s) on the screen canvas.");
            }

            case "canvas_clear":
            {
                var who = a["who"]?.ToString() ?? "all";
                if (_canvasWin == null) return Task.FromResult<string?>("Canvas is already empty.");
                int removed = _canvasWin.Clear(who);
                if (!_canvasWin.HasAnyInk && !_canvasWin.IsDrawMode) CloseCanvas();
                return Task.FromResult<string?>(removed > 0 ? $"Cleared {removed} item(s)." : "Canvas cleared.");
            }

            case "canvas_mode":
            {
                var mode = (a["mode"]?.ToString() ?? "").Trim().ToLowerInvariant();
                switch (mode)
                {
                    case "draw":
                        OpenCanvas(drawMode: true);
                        if (_live != null && !_sharing) SetSharing(true);
                        return Task.FromResult<string?>("Screen canvas open in draw mode. The user can now draw on their screen.");
                    case "passthrough":
                    case "view":
                        if (_canvasWin == null) OpenCanvas(drawMode: false);
                        else SetCanvasDrawMode(false);
                        return Task.FromResult<string?>("Screen canvas set to click-through mode.");
                    case "close":
                    case "off":
                        CloseCanvas();
                        return Task.FromResult<string?>("Screen canvas closed.");
                    default:
                        return Task.FromResult<string?>("Unknown mode. Use draw, passthrough, or close.");
                }
            }
        }
        return Task.FromResult<string?>(null);
    }
}
