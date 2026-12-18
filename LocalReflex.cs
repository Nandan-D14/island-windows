using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Island;

// $0 Local Reflex Engine (<50ms, zero API calls):
//  - Runs instant local desktop commands before hitting Gemini (scroll, follow-up "more/again",
//    tabs, zoom, window snap, media/volume, show/click numbers, open common apps/folders)
//  - Loads custom multi-step user voice/text routines from %APPDATA%\Island\shortcuts.md
public partial class MainWindow
{
    static readonly string ShortcutsMdPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Island", "shortcuts.md");

    Func<Task<string>>? _lastReflex;
    DateTime _lastReflexAt;

    async Task<string?> TryLocalReflexAsync(string raw)
    {
        var q = raw.Trim();
        if (q == "" || q.Length > 72) return null;
        var s = Regex.Replace(q.ToLowerInvariant().TrimEnd('.', '!', '?'), @"\s+", " ");

        // Follow-up within 15 seconds ("more", "a little more", "again")
        if (s is "more" or "a little more" or "bit more" or "again" or "keep going" or "once more")
        {
            if (_lastReflex != null && (DateTime.Now - _lastReflexAt).TotalSeconds <= 15)
            {
                _lastReflexAt = DateTime.Now;
                return await _lastReflex();
            }
            return null;
        }

        // Open/edit shortcuts.md
        if (s is "edit shortcuts" or "open shortcuts" or "shortcuts.md")
        {
            EnsureShortcutsTemplate();
            Shell(ShortcutsMdPath);
            return $"Opened shortcuts.md ({ShortcutsMdPath})";
        }

        // Custom user routines from shortcuts.md
        var routine = FindMarkdownShortcut(s);
        if (routine != null)
        {
            var results = new List<string>();
            foreach (var step in routine)
            {
                var r = await TryLocalReflexStepAsync(step);
                if (r != null) results.Add(r);
                await Task.Delay(140);
            }
            return results.Count > 0 ? "Ran routine: " + string.Join(" · ", results) : "Routine finished.";
        }

        var result = await TryLocalReflexStepAsync(s);
        _pendingToolImage = null;
        _pendingToolImageCaption = null;
        return result;
    }

    async Task<string?> TryLocalReflexStepAsync(string s)
    {
        // 1. Set-of-Mark badges: "show numbers", "hide numbers", "click 4"
        if (s is "show numbers" or "numbers" or "label controls" or "show badges")
        {
            return await ExecAgent("show_numbers", new JsonObject());
        }
        if (s is "hide numbers" or "clear numbers" or "hide badges" or "clear badges")
        {
            return await ExecAgent("show_numbers", new JsonObject { ["clear"] = true });
        }
        var clickNum = Regex.Match(s, @"^(?:(double|right)\s+)?click\s+#?(\d{1,2})$");
        if (clickNum.Success)
        {
            var btn = clickNum.Groups[1].Success ? clickNum.Groups[1].Value : "left";
            var id = int.Parse(clickNum.Groups[2].Value);
            return await ExecAgent("click_number", new JsonObject { ["id"] = id, ["button"] = btn });
        }

        // 2. Scroll reflexes
        var scr = Regex.Match(s, @"^scroll\s+(down|up|left|right)(?:\s+(a bit|a little|a lot|\d{1,2}))?$");
        if (scr.Success)
        {
            var dir = scr.Groups[1].Value;
            var mod = scr.Groups[2].Value;
            int amt = mod switch
            {
                "a bit" or "a little" => 3,
                "a lot" => 12,
                "" => 6,
                _ => int.TryParse(mod, out var n) ? Math.Clamp(n, 1, 20) : 6
            };
            Func<Task<string>> fn = async () =>
            {
                if (GetForegroundWindow() == _hwnd && _prevFg != IntPtr.Zero) { Front(_prevFg); await Task.Delay(35); }
                bool horiz = dir is "left" or "right";
                int delta = (dir is "up" or "right" ? 120 : -120) * amt;
                if (horiz && dir == "left") delta = -120 * amt;
                SendMouse(horiz ? 0x01000u : 0x0800u, 0, 0, unchecked((uint)delta));
                return $"Scrolled {dir} ({amt})";
            };
            _lastReflex = fn;
            _lastReflexAt = DateTime.Now;
            return await fn();
        }

        // Risky keystrokes (like close tab = ctrl+w) go through Safety.Gate / Local
        if (s == "close tab")
            return await Local("press_keys", new JsonObject { ["keys"] = "ctrl+w" });

        // 3. Browser / editor shortcuts (instant, zero API)
        (string keys, string label)? keyCmd = s switch
        {
            "next tab" => ("ctrl+tab", "Next tab"),
            "prev tab" or "previous tab" => ("ctrl+shift+tab", "Previous tab"),
            "new tab" => ("ctrl+t", "New tab"),
            "reopen tab" => ("ctrl+shift+t", "Reopened tab"),
            "zoom in" => ("ctrl+=", "Zoomed in"),
            "zoom out" => ("ctrl+-", "Zoomed out"),
            "reset zoom" => ("ctrl+0", "Reset zoom"),
            "refresh" or "reload" => ("ctrl+r", "Refreshed"),
            "go back" or "back" => ("alt+left", "Back"),
            "go forward" or "forward" => ("alt+right", "Forward"),
            "page down" => ("pagedown", "Page down"),
            "page up" => ("pageup", "Page up"),
            "copy" => ("ctrl+c", "Copied"),
            "paste" => ("ctrl+v", "Pasted"),
            "undo" => ("ctrl+z", "Undid"),
            _ => null
        };
        if (keyCmd is var (keys, label))
        {
            Func<Task<string>> fn = async () =>
            {
                if (GetForegroundWindow() == _hwnd && _prevFg != IntPtr.Zero) { Front(_prevFg); await Task.Delay(35); }
                await PressKeys(keys, 1);
                return label;
            };
            _lastReflex = fn;
            _lastReflexAt = DateTime.Now;
            return await fn();
        }

        // 4. Window snapping reflexes
        if (s is "snap left" or "snap right" or "maximize" or "minimize" or "minimize window")
        {
            var pos = s switch { "snap left" => "left", "snap right" => "right", "maximize" => "maximize", _ => "minimize" };
            if (_prevFg != IntPtr.Zero)
            {
                Front(_prevFg);
                await Task.Delay(30);
                var combo = pos switch { "left" => "win+left", "right" => "win+right", "maximize" => "win+up", _ => "win+down" };
                await PressKeys(combo, 1);
                return $"Window {pos}";
            }
        }

        // 5. Media & Volume reflexes
        if (s is "mute" or "unmute" or "toggle mute") return await Local("mute", new JsonObject { ["on"] = s == "mute" ? true : s == "unmute" ? false : !(Audio.Get()?.mute ?? false) });
        if (s is "volume up" or "louder") return await Local("change_volume", new JsonObject { ["delta"] = 10 });
        if (s is "volume down" or "quieter") return await Local("change_volume", new JsonObject { ["delta"] = -10 });
        var volM = Regex.Match(s, @"^(?:set\s+)?volume\s+(?:to\s+)?(\d{1,3})%?$");
        if (volM.Success) return await Local("set_volume", new JsonObject { ["level"] = Math.Clamp(int.Parse(volM.Groups[1].Value), 0, 100) });
        if (s is "play" or "pause" or "play pause" or "resume") return await Local("play_pause", new JsonObject());
        if (s is "next track" or "next song" or "skip") return await Local("next_track", new JsonObject());
        if (s is "previous track" or "prev track" or "previous song") return await Local("previous_track", new JsonObject());

        // 6. Fast app / folder launch
        var openM = Regex.Match(s, @"^open\s+(downloads|desktop|documents|pictures|music|videos|calculator|calc|notepad|settings|terminal|explorer|files)$");
        if (openM.Success)
        {
            var what = openM.Groups[1].Value;
            var target = what switch
            {
                "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "music" => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                "videos" => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                "calculator" or "calc" => "calc.exe",
                "notepad" => "notepad.exe",
                "settings" => "ms-settings:",
                "terminal" => "wt.exe",
                _ => "explorer.exe"
            };
            Shell(target);
            return $"Opened {what}";
        }

        return null;
    }

    static void EnsureShortcutsTemplate()
    {
        if (File.Exists(ShortcutsMdPath)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShortcutsMdPath)!);
            File.WriteAllText(ShortcutsMdPath,
                "# Island Local Shortcuts ($0, instant)\n" +
                "# Define a heading with your trigger phrase, then bullet local commands.\n\n" +
                "## focus mode\n" +
                "- mute\n" +
                "- snap left\n\n" +
                "## quick desk\n" +
                "- open downloads\n" +
                "- snap right\n");
        }
        catch { }
    }

    static List<string>? FindMarkdownShortcut(string trigger)
    {
        if (!File.Exists(ShortcutsMdPath)) return null;
        try
        {
            string? current = null;
            List<string>? steps = null;
            foreach (var rawLine in File.ReadAllLines(ShortcutsMdPath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("## "))
                {
                    if (current != null && steps != null && steps.Count > 0) return steps;
                    current = null; steps = null;
                    var name = line[3..].Trim().ToLowerInvariant();
                    if (name == trigger) { current = name; steps = []; }
                }
                else if (current != null && (line.StartsWith("- ") || line.StartsWith("* ")))
                {
                    var st = line[2..].Trim().ToLowerInvariant();
                    if (st != "") steps!.Add(st);
                }
            }
            if (current != null && steps != null && steps.Count > 0) return steps;
        }
        catch { }
        return null;
    }
}
