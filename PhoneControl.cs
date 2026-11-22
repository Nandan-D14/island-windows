using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island;

// Two-way Android control over Wireless Debugging (ADB over Wi-Fi / Tailscale) + USB:
//  - zero setup: uses installed adb if present, or downloads official Android platform-tools once (~6 MB)
//  - pairs with Android 11+ Wireless Debugging (ip:port + 6-digit code) and reconnects automatically
//  - lets Gemini check phone battery/notifications, ring lost phone, open apps/Maps/URLs, push files/links,
//    control phone media/volume/screen, place calls (always asks first), and see/tap/swipe/type on the phone
public partial class MainWindow
{
    static readonly string AdbRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Island", "adb");
    static readonly HttpClient AdbHttp = new() { Timeout = TimeSpan.FromMinutes(2) };
    static readonly SemaphoreSlim AdbInstallLock = new(1, 1);
    string? _adbExe;
    int? _savedAlarmVol;
    CancellationTokenSource? _ringCts;

    // also shared with Remote.cs so Web Remote phones get links/clipboard/ring even without ADB
    readonly List<(string text, DateTime at)> _phoneInbox = [];
    DateTime _phoneRingUntil;

    static IEnumerable<JsonObject> PhoneTools() =>
    [
        OptTool("phone_status", "Get the connected Android phone's model, battery %, charging state, Wi-Fi, and active app.", []),
        OptTool("phone_ring", "Ring and vibrate the user's phone loudly to help find it (even on silent), or stop ringing.",
            ["on"], ("on", "boolean", "true = start ringing, false = stop")),
        OptTool("phone_open", "Open an app (e.g. whatsapp, youtube, spotify, instagram, camera, maps, zerodha), a URL, or Google Maps navigation on the Android phone.",
            [],
            ("app", "string", "app name on the phone, e.g. whatsapp, spotify, youtube, chrome, camera"),
            ("url", "string", "https:// URL or deep link to open on the phone"),
            ("navigate_to", "string", "place or address to start Google Maps navigation on the phone")),
        OptTool("phone_call", "Dial or call a phone number on the Android phone (always asks user confirmation first).",
            ["number"], ("number", "string", "phone number, e.g. +919876543210")),
        OptTool("phone_notifications", "Read recent notifications on the Android phone (WhatsApp, SMS, alerts, missed calls).", []),
        OptTool("send_to_phone", "Send text, a link, or a file from the PC to the user's phone (/sdcard/Download for files, clipboard/browser for text/links).",
            [],
            ("text", "string", "text or URL to send to the phone"),
            ("file_path", "string", "full path of a PC file to push to the phone's Downloads folder")),
        OptTool("phone_control", "Control media, volume, lock/wake, or navigation keys on the Android phone.",
            ["action"], ("action", "string", "play_pause, next, previous, vol_up, vol_down, mute, wake, lock, home, back, recents, notifications")),
        OptTool("phone_look", "Take a screenshot of the Android phone's screen and answer a question (includes 0..1000 coordinates for phone_tap).",
            ["question"], ("question", "string", "what to check or find on the phone screen")),
        OptTool("phone_tap", "Tap (x,y) on the Android phone screen using 0..1000 normalized coordinates from phone_look.",
            ["x", "y"], ("x", "number", "0..1000 horizontal"), ("y", "number", "0..1000 vertical")),
        OptTool("phone_swipe", "Swipe/scroll on the Android phone screen.",
            ["direction"], ("direction", "string", "up (scroll down), down (scroll up), left, or right")),
        OptTool("phone_type", "Type text into the focused field on the Android phone.",
            ["text"], ("text", "string", "text to type"), ("press_enter", "boolean", "true to press Enter/Send after")),
    ];

    // ================= UI hooks (Controls › Phone) =================
    void InitPhoneAdb()
    {
        AdbAddrBox.Text = _ai.PhoneAdbAddr;
        _ = RefreshAdbUiAsync(autoConnect: _ai.PhoneAdbAddr != "");
    }

    async void OnAdbConnect(object s, RoutedEventArgs e)
    {
        var addr = AdbAddrBox.Text.Trim();
        var pairRaw = AdbCodeBox.Text.Trim();
        AdbConnectBtn.IsEnabled = false;
        AdbStatus.Text = "Preparing Android bridge…";
        try
        {
            var adb = await EnsureAdbAsync(st => Dispatcher.InvokeAsync(() => AdbStatus.Text = st));
            if (adb == null) { AdbStatus.Text = "Couldn't download Android platform-tools (check internet)."; return; }

            // optional Wireless Debugging pair step: accepts "123456", "39123 123456" (pairPort + code), or "192.168.1.5:39123 123456"
            if (pairRaw != "")
            {
                string pairTarget = addr, code = pairRaw;
                var parts = pairRaw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    code = parts[^1];
                    if (parts[0].Contains(':')) pairTarget = parts[0];
                    else if (addr.Contains(':')) pairTarget = addr.Split(':')[0] + ":" + parts[0];
                }
                if (pairTarget == "") { AdbStatus.Text = "Enter Phone IP:Port first."; return; }
                AdbStatus.Text = $"Pairing with {pairTarget}…";
                var (_, po) = await RunAdbAsync($"pair {QuoteArg(pairTarget)} {QuoteArg(code)}", 15000);
                if (!po.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
                {
                    AdbStatus.Text = "Pair failed: " + FirstLine(po);
                    return;
                }
                AdbCodeBox.Clear();
            }

            if (addr != "")
            {
                AdbStatus.Text = $"Connecting to {addr}…";
                var (_, co) = await RunAdbAsync($"connect {QuoteArg(addr)}", 10000);
                if (co.Contains("connected to", StringComparison.OrdinalIgnoreCase))
                {
                    _ai.PhoneAdbAddr = addr; _ai.Save();
                }
                else
                {
                    AdbStatus.Text = FirstLine(co);
                    return;
                }
            }
            EndTyping();
            await RefreshAdbUiAsync(autoConnect: false);
        }
        finally { AdbConnectBtn.IsEnabled = true; }
    }

    async void OnAdbDisconnect(object s, RoutedEventArgs e)
    {
        await RunAdbAsync("disconnect", 5000);
        _ai.PhoneAdbAddr = ""; _ai.Save();
        await RefreshAdbUiAsync(false);
    }

    async Task RefreshAdbUiAsync(bool autoConnect)
    {
        var adb = FindExistingAdb();
        if (adb == null)
        {
            AdbStatus.Text = "Turn on Wireless debugging on Android, enter IP:Port, and click Connect (tools auto-install once).";
            return;
        }
        var serial = await GetPhoneSerialAsync(autoConnect);
        if (serial == null)
        {
            AdbStatus.Text = _ai.PhoneAdbAddr != ""
                ? $"Offline ({_ai.PhoneAdbAddr}) · unlock phone or update port from Wireless debugging"
                : "Not connected · plug in USB or enter Wireless debugging IP:Port";
            return;
        }
        var (_, model) = await AdbShellAsync(serial, "getprop ro.product.model");
        var (_, bat) = await AdbShellAsync(serial, "dumpsys battery");
        var lvl = Regex.Match(bat, @"level:\s*(\d+)").Groups[1].Value;
        AdbStatus.Text = $"\u2713 Connected: {model.Trim()}" + (lvl != "" ? $" \u00B7 {lvl}%" : "") + $" ({serial})";
    }

    // ================= ADB locator + one-time downloader =================
    string? FindExistingAdb()
    {
        if (_adbExe != null && File.Exists(_adbExe)) return _adbExe;
        string[] candidates =
        [
            Path.Combine(AdbRoot, "platform-tools", "adb.exe"),
            Path.Combine(AdbRoot, "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"),
        ];
        foreach (var c in candidates) if (File.Exists(c)) return _adbExe = c;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = Path.Combine(dir.Trim(), "adb.exe"); if (File.Exists(p)) return _adbExe = p; } catch { }
        }
        return null;
    }

    async Task<string?> EnsureAdbAsync(Action<string>? status = null)
    {
        if (FindExistingAdb() is string have) return have;
        await AdbInstallLock.WaitAsync();
        try
        {
            if (FindExistingAdb() is string have2) return have2;
            status?.Invoke("Downloading Android Wireless bridge (one-time, ~6 MB)…");
            Directory.CreateDirectory(AdbRoot);
            var zip = Path.Combine(Path.GetTempPath(), "island-platform-tools.zip");
            try
            {
                var bytes = await AdbHttp.GetByteArrayAsync("https://dl.google.com/android/repository/platform-tools-latest-windows.zip");
                await File.WriteAllBytesAsync(zip, bytes);
                ZipFile.ExtractToDirectory(zip, AdbRoot, overwriteFiles: true);
            }
            finally { try { File.Delete(zip); } catch { } }
            return FindExistingAdb();
        }
        catch { return null; }
        finally { AdbInstallLock.Release(); }
    }

    async Task<(int code, string output)> RunAdbAsync(string args, int timeoutMs = 10000)
    {
        var adb = FindExistingAdb() ?? await EnsureAdbAsync();
        if (adb == null) return (-1, "ADB not installed.");
        try
        {
            using var p = Process.Start(new ProcessStartInfo(adb, args)
            {
                CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            })!;
            using var cts = new CancellationTokenSource(timeoutMs);
            var stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = p.StandardError.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            var combined = ((await stdout) + "\n" + (await stderr)).Trim();
            return (p.ExitCode, combined);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    async Task<(int code, byte[] data)> RunAdbBytesAsync(string serial, string args, int timeoutMs = 12000)
    {
        var adb = FindExistingAdb();
        if (adb == null) return (-1, []);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(adb, $"-s {QuoteArg(serial)} {args}")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            using var cts = new CancellationTokenSource(timeoutMs);
            using var ms = new MemoryStream();
            await p.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token);
            await p.WaitForExitAsync(cts.Token);
            return (p.ExitCode, ms.ToArray());
        }
        catch { return (-1, []); }
    }

    Task<(int code, string output)> AdbShellAsync(string serial, string cmd, int timeoutMs = 10000) =>
        RunAdbAsync($"-s {QuoteArg(serial)} shell {cmd}", timeoutMs);

    async Task<string?> GetPhoneSerialAsync(bool tryReconnect = true)
    {
        if (FindExistingAdb() == null) return null;
        var (_, list) = await RunAdbAsync("devices", 5000);
        var serial = ParseDeviceSerial(list);
        if (serial != null) return serial;
        if (tryReconnect && _ai.PhoneAdbAddr != "")
        {
            await RunAdbAsync($"connect {QuoteArg(_ai.PhoneAdbAddr)}", 5000);
            (_, list) = await RunAdbAsync("devices", 4000);
            return ParseDeviceSerial(list);
        }
        return null;
    }

    static string? ParseDeviceSerial(string devicesOutput)
    {
        foreach (var line in devicesOutput.Split('\n').Skip(1))
        {
            var parts = line.Trim().Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[1].Trim() == "device") return parts[0].Trim();
        }
        return null;
    }

    static string QuoteArg(string s) => "\"" + s.Replace("\"", "") + "\"";
    static string FirstLine(string s) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "Failed";

    // ================= Tool Execution =================
    async Task<string?> ExecPhone(string name, JsonObject a)
    {
        if (!name.StartsWith("phone_") && name != "send_to_phone") return null;
        string S(string k) => a[k]?.ToString() ?? "";
        double D(string k, double def = 0) => a[k] != null && double.TryParse(a[k]!.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : def;
        bool B(string k, bool def = false) => a[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : def;

        // send_to_phone and phone_ring also work with Web Remote even if Wireless ADB isn't paired yet
        if (name == "send_to_phone")
        {
            var txt = S("text").Trim();
            var fp = S("file_path").Trim();
            if (txt != "") { _phoneInbox.Insert(0, (txt, DateTime.Now)); while (_phoneInbox.Count > 15) _phoneInbox.RemoveAt(_phoneInbox.Count - 1); }
            var ser = await GetPhoneSerialAsync();
            if (ser == null)
                return txt != "" && _remote != null ? "Sent to your Phone Remote page (connect Wireless debugging in Controls › Phone for direct push)." : NoPhoneMsg();
            if (fp != "")
            {
                if (!File.Exists(fp)) return $"File not found: {fp}";
                var dest = "/sdcard/Download/" + Path.GetFileName(fp);
                var (c, o) = await RunAdbAsync($"-s {QuoteArg(ser)} push {QuoteArg(fp)} {QuoteArg(dest)}", 60000);
                if (c != 0) return "Couldn't push file: " + FirstLine(o);
                await AdbShellAsync(ser, $"am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d \"file://{dest}\"");
                return $"Sent {Path.GetFileName(fp)} to Phone Downloads";
            }
            if (txt.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || txt.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                await AdbShellAsync(ser, $"input keyevent KEYCODE_WAKEUP; am start -a android.intent.action.VIEW -d {EscapeShell(txt)}");
                return "Opened link on your phone";
            }
            await AdbShellAsync(ser, $"cmd clipboard set-text {EscapeShell(txt)}");
            return "Copied to your phone's clipboard";
        }

        if (name == "phone_ring")
        {
            bool on = B("on", true);
            _phoneRingUntil = on ? DateTime.Now.AddSeconds(20) : DateTime.MinValue;
            _ringCts?.Cancel();
            var ser = await GetPhoneSerialAsync();
            if (ser == null) return _remote != null && on ? "Ringing open Phone Remote page (connect Android Wireless debugging for loud hardware ring)." : NoPhoneMsg();
            if (!on)
            {
                if (_savedAlarmVol is int sv) { await AdbShellAsync(ser, $"cmd media_session volume --stream 4 --set {sv}"); _savedAlarmVol = null; }
                await AdbShellAsync(ser, "am force-stop com.android.deskclock; input keyevent KEYCODE_VOLUME_MUTE; input keyevent KEYCODE_VOLUME_MUTE");
                return "Stopped ringing phone";
            }
            var (_, volOut) = await AdbShellAsync(ser, "cmd media_session volume --stream 4 --get");
            var vm = Regex.Match(volOut, @"volume is (\d+) in range \[(\d+)\.\.(\d+)\]");
            if (vm.Success) _savedAlarmVol = int.Parse(vm.Groups[1].Value);
            int maxV = vm.Success ? int.Parse(vm.Groups[3].Value) : 7;
            await AdbShellAsync(ser, $"input keyevent KEYCODE_WAKEUP; cmd media_session volume --stream 4 --set {maxV}");
            var cts = _ringCts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                for (int i = 0; i < 6 && !cts.IsCancellationRequested; i++)
                {
                    await AdbShellAsync(ser, "cmd notification post -S bigtext -t 'Island' 'find_me' 'Finding your phone…'; cmd vibrator vibrate 1200");
                    await Task.Delay(2600, cts.Token).ContinueWith(_ => { });
                }
            });
            return "Ringing & vibrating your phone";
        }

        var serial = await GetPhoneSerialAsync();
        if (serial == null) return NoPhoneMsg();

        switch (name)
        {
            case "phone_status":
            {
                var (_, model) = await AdbShellAsync(serial, "getprop ro.product.model");
                var (_, bat) = await AdbShellAsync(serial, "dumpsys battery");
                var (_, wifi) = await AdbShellAsync(serial, "dumpsys wifi | grep -E 'mWifiInfo|SSID'");
                var (_, top) = await AdbShellAsync(serial, "dumpsys window | grep -E 'mCurrentFocus|mFocusedApp'");
                var lvl = Regex.Match(bat, @"level:\s*(\d+)").Groups[1].Value;
                bool chg = Regex.IsMatch(bat, @"(AC|USB|Wireless) powered:\s*true");
                var ssid = Regex.Match(wifi, @"SSID:\s*""?([^"",\r\n]+)""?").Groups[1].Value;
                var app = Regex.Match(top, @"([a-zA-Z0-9_.]+)/[a-zA-Z0-9_.$]+").Groups[1].Value;
                return $"{model.Trim()}: battery {lvl}%{(chg ? " (charging)" : "")}" +
                       (ssid != "" && ssid != "<unknown ssid>" ? $", Wi-Fi {ssid}" : "") +
                       (app != "" ? $", active app {app}" : "");
            }
            case "phone_open":
            {
                await AdbShellAsync(serial, "input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard");
                var nav = S("navigate_to").Trim();
                if (nav != "")
                {
                    var uri = "google.navigation:q=" + Uri.EscapeDataString(nav);
                    await AdbShellAsync(serial, $"am start -a android.intent.action.VIEW -d {EscapeShell(uri)}");
                    return $"Started Maps navigation to {nav} on your phone";
                }
                var url = S("url").Trim();
                if (url != "")
                {
                    await AdbShellAsync(serial, $"am start -a android.intent.action.VIEW -d {EscapeShell(url)}");
                    return $"Opened {url} on your phone";
                }
                var app = S("app").Trim();
                if (app == "") return "Specify app, url, or navigate_to.";
                var pkg = await ResolveAndroidPackageAsync(serial, app);
                if (pkg == null) return $"Couldn't find an app matching “{app}” on your phone.";
                await AdbShellAsync(serial, $"monkey -p {pkg} -c android.intent.category.LAUNCHER 1");
                return $"Opened {app} on your phone";
            }
            case "phone_call":
            {
                var num = Regex.Replace(S("number"), @"[^\d+*#]", "");
                if (num.Length < 3) return "Invalid phone number.";
                await AdbShellAsync(serial, "input keyevent KEYCODE_WAKEUP");
                var (_, r) = await AdbShellAsync(serial, $"am start -a android.intent.action.CALL -d tel:{num}");
                if (r.Contains("Permission Denial", StringComparison.OrdinalIgnoreCase) || r.Contains("Error", StringComparison.OrdinalIgnoreCase))
                {
                    await AdbShellAsync(serial, $"am start -a android.intent.action.DIAL -d tel:{num}");
                    return $"Opened dialer with {num} on your phone (tap call)";
                }
                return $"Calling {num} on your phone";
            }
            case "phone_notifications":
            {
                var (_, dump) = await AdbShellAsync(serial, "dumpsys notification --noredact", 12000);
                return ParsePhoneNotifications(dump);
            }
            case "phone_control":
            {
                var act = S("action").Trim().ToLowerInvariant();
                if (act == "notifications") { await AdbShellAsync(serial, "cmd statusbar expand-notifications"); return "Expanded phone notifications"; }
                var key = act switch
                {
                    "play_pause" or "play" or "pause" => "KEYCODE_MEDIA_PLAY_PAUSE",
                    "next" => "KEYCODE_MEDIA_NEXT",
                    "previous" or "prev" => "KEYCODE_MEDIA_PREVIOUS",
                    "vol_up" or "volume_up" => "KEYCODE_VOLUME_UP",
                    "vol_down" or "volume_down" => "KEYCODE_VOLUME_DOWN",
                    "mute" => "KEYCODE_VOLUME_MUTE",
                    "wake" => "KEYCODE_WAKEUP",
                    "lock" or "sleep" => "KEYCODE_SLEEP",
                    "home" => "KEYCODE_HOME",
                    "back" => "KEYCODE_BACK",
                    "recents" => "KEYCODE_APP_SWITCH",
                    _ => ""
                };
                if (key == "") return $"Unknown phone action “{act}”.";
                await AdbShellAsync(serial, $"input keyevent {key}");
                return $"Phone: {act}";
            }
            case "phone_look":
            {
                var (_, png) = await RunAdbBytesAsync(serial, "exec-out screencap -p", 12000);
                if (png.Length < 100) return "Couldn't capture phone screen (is it locked or showing a secure banking app?).";
                var jpg = PngToJpeg(png, 1080, 65);
                return await Gemini.Vision(_ai.Key, _ai.TextModel, jpg, "[Android phone screen — use 0..1000 coordinates for phone_tap] " + S("question"));
            }
            case "phone_tap":
            {
                var (pw, ph) = await GetPhoneSizeAsync(serial);
                int px = (int)Math.Round(Math.Clamp(D("x"), 0, 1000) / 1000.0 * pw);
                int py = (int)Math.Round(Math.Clamp(D("y"), 0, 1000) / 1000.0 * ph);
                await AdbShellAsync(serial, $"input tap {px} {py}");
                return $"Tapped phone ({D("x"):0}, {D("y"):0})";
            }
            case "phone_swipe":
            {
                var (pw, ph) = await GetPhoneSizeAsync(serial);
                var dir = S("direction").Trim().ToLowerInvariant();
                var (x1, y1, x2, y2) = dir switch
                {
                    "down" => (pw / 2, ph / 4, pw / 2, ph * 3 / 4),
                    "left" => (pw * 4 / 5, ph / 2, pw / 5, ph / 2),
                    "right" => (pw / 5, ph / 2, pw * 4 / 5, ph / 2),
                    _ => (pw / 2, ph * 3 / 4, pw / 2, ph / 4) // "up" = scroll down content
                };
                await AdbShellAsync(serial, $"input swipe {x1} {y1} {x2} {y2} 260");
                return $"Swiped {dir} on phone";
            }
            case "phone_type":
            {
                var raw = S("text");
                // adb input text encodes spaces as %s and escapes shell metacharacters
                var escaped = Regex.Replace(raw, @"([""'`$\\&|;<>() ])", m => m.Value == " " ? "%s" : "\\" + m.Value);
                await AdbShellAsync(serial, $"input text \"{escaped}\"");
                if (B("press_enter")) await AdbShellAsync(serial, "input keyevent KEYCODE_ENTER");
                return B("press_enter") ? "Typed and sent on phone" : "Typed on phone";
            }
        }
        return null;
    }

    static string NoPhoneMsg() =>
        "No Android phone is connected yet. Open Controls › Phone in Island, turn on Wireless debugging on your Android phone, and connect its IP:Port (or plug in USB).";

    static string EscapeShell(string s) => "'" + s.Replace("'", "'\\''") + "'";

    static readonly Dictionary<string, string> KnownAndroidApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["whatsapp"] = "com.whatsapp", ["youtube"] = "com.google.android.youtube", ["spotify"] = "com.spotify.music",
        ["instagram"] = "com.instagram.android", ["telegram"] = "org.telegram.messenger", ["chrome"] = "com.android.chrome",
        ["gmail"] = "com.google.android.gm", ["maps"] = "com.google.android.apps.maps", ["google maps"] = "com.google.android.apps.maps",
        ["camera"] = "com.android.camera", ["settings"] = "com.android.settings", ["messages"] = "com.google.android.apps.messaging",
        ["sms"] = "com.google.android.apps.messaging", ["phone"] = "com.google.android.dialer", ["clock"] = "com.google.android.deskclock",
        ["zerodha"] = "com.zerodha.kite3", ["kite"] = "com.zerodha.kite3", ["groww"] = "com.nextbillion.groww",
        ["upstox"] = "in.upstox.app", ["gpay"] = "com.google.android.apps.nbu.paisa.user", ["google pay"] = "com.google.android.apps.nbu.paisa.user",
        ["phonepe"] = "com.phonepe.app", ["paytm"] = "net.one97.paytm", ["netflix"] = "com.netflix.mediaclient",
        ["discord"] = "com.discord", ["twitter"] = "com.twitter.android", ["x"] = "com.twitter.android",
    };

    async Task<string?> ResolveAndroidPackageAsync(string serial, string name)
    {
        var key = name.Trim().ToLowerInvariant();
        var (_, raw) = await AdbShellAsync(serial, "pm list packages");
        var pkgs = raw.Split('\n').Select(l => l.Trim().Replace("package:", "")).Where(p => p != "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (KnownAndroidApps.TryGetValue(key, out var known) && pkgs.Contains(known)) return known;
        var token = Regex.Replace(key, @"[^a-z0-9]", "");
        return pkgs.FirstOrDefault(p => p.EndsWith("." + token, StringComparison.OrdinalIgnoreCase))
            ?? pkgs.FirstOrDefault(p => p.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    async Task<(int w, int h)> GetPhoneSizeAsync(string serial)
    {
        var (_, s) = await AdbShellAsync(serial, "wm size");
        var m = Regex.Match(s, @"(\d+)x(\d+)", RegexOptions.RightToLeft);
        return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : (1080, 2400);
    }

    static string ParsePhoneNotifications(string dump)
    {
        var items = new List<string>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(dump, @"NotificationRecord\([^)]*pkg=([a-zA-Z0-9_.]+)[\s\S]*?(?=NotificationRecord\(|\z)"))
        {
            var pkg = m.Groups[1].Value;
            if (pkg is "android" or "com.android.systemui") continue;
            var block = m.Value;
            var title = Regex.Match(block, @"android\.title=(?:String\s*\()?([^\r\n)]+)").Groups[1].Value.Trim();
            var text = Regex.Match(block, @"android\.text=(?:String\s*\()?([^\r\n)]+)").Groups[1].Value.Trim();
            if (title is "" or "null" && text is "" or "null") continue;
            var shortApp = pkg.Split('.').Last();
            var line = $"{shortApp}: {title}" + (text is not ("" or "null") ? $" — {Trim(text, 100)}" : "");
            if (seen.Add(line)) items.Add(line);
            if (items.Count >= 12) break;
        }
        return items.Count == 0 ? "No active notifications on your phone." : string.Join("\n", items);
    }

    static byte[] PngToJpeg(byte[] png, int maxWidth, int quality)
    {
        using var inp = new MemoryStream(png);
        var dec = BitmapDecoder.Create(inp, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = dec.Frames[0];
        if (frame.PixelWidth > maxWidth)
        {
            double sc = (double)maxWidth / frame.PixelWidth;
            frame = new TransformedBitmap(frame, new ScaleTransform(sc, sc));
        }
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(frame));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
