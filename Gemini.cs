using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NAudio.Wave;

namespace Island;

// ---------- Settings (API key encrypted with Windows DPAPI, per-user) ----------
class AiSettings
{
    public string KeyEnc { get; set; } = "";
    public string TextModel { get; set; } = "";
    public string LiveModel { get; set; } = "";
    public bool WakeWord { get; set; } = true;
    public bool Lyrics { get; set; } = true;
    public bool AiEnabled { get; set; } = true;
    public Dictionary<string, string> Perms { get; set; } = [];
    public bool RemoteOn { get; set; }
    public string RemoteTokenEnc { get; set; } = "";
    public bool Brief { get; set; } = true;
    public string LastBrief { get; set; } = "";
    public string Accent { get; set; } = "";
    public string PillStyle { get; set; } = "Glass";
    public string Hotkey { get; set; } = "Alt";
    public int Screen { get; set; }
    public bool StartWithWindows { get; set; } = true;
    public string UpdateRepo { get; set; } = "";
    public string LastUpdateCheck { get; set; } = "";
    public List<string> MutedApps { get; set; } = [];
    public bool Onboarded { get; set; }
    public DateTime? DndUntil { get; set; }          // island Do Not Disturb (DateTime.MaxValue = until turned off)
    public string NotifMode { get; set; } = "Popups"; // Popups · Silent · Off
    public bool HoldWhenBusy { get; set; } = true;     // pop-ups wait while you type, watch full screen or are on a call
    public string VoiceView { get; set; } = "Small";  // Small (dot + caption) · Full (orb panel)
    public string Voice { get; set; } = "";           // Gemini's voice: "" = default, Aoede, Puck, Kore, Charon
    public bool Chimes { get; set; } = true;          // soft sound when voice starts / ends
    public string ChatPopRect { get; set; } = "";     // pop-out chat window: "x,y,w,h"
    public bool ChatPopPin { get; set; } = true;      // pop-out chat stays on top
    public bool ChatPopped { get; set; }              // reopen the pop-out at start
    public bool AlwaysTop { get; set; }               // never tuck away over full-screen apps; stay on top of everything
    public string PhoneAdbAddr { get; set; } = "";    // Android Wireless Debugging ip:port for auto-reconnect

    // phone pairing secret, encrypted with DPAPI like the API key
    [System.Text.Json.Serialization.JsonIgnore]
    public string RemoteToken
    {
        get
        {
            try { return RemoteTokenEnc == "" ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(RemoteTokenEnc), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }
        set => RemoteTokenEnc = value == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }

    static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Island", "ai.json");

    // never serialized: only the DPAPI-encrypted KeyEnc is written to disk
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key
    {
        get
        {
            try { return KeyEnc == "" ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(KeyEnc), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }
        set => KeyEnc = value == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }

    public static AiSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var raw = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AiSettings>(raw) ?? new();
                // older builds also wrote the key in plain text: move it into the encrypted field and rewrite the file without it
                if (JsonNode.Parse(raw)?["Key"]?.GetValue<string>() is string plain)
                {
                    if (s.KeyEnc == "" && plain != "") s.Key = plain;
                    s.Save();
                }
                return s;
            }
        }
        catch { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}

// ---------- Gemini REST (text + function calling) ----------
static class Gemini
{
    const string Base = "https://generativelanguage.googleapis.com/v1beta";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    // Gemini often answers 503 "high demand" for a moment – retry once quickly; Generate() then falls back to another model
    static async Task<HttpResponseMessage> SendRetry(HttpRequestMessage req)
    {
        var body = req.Content == null ? null : await req.Content.ReadAsStringAsync();
        for (int i = 0; ; i++)
        {
            var r = new HttpRequestMessage(req.Method, req.RequestUri);
            foreach (var h in req.Headers) r.Headers.TryAddWithoutValidation(h.Key, h.Value);
            if (body != null) r.Content = new StringContent(body, Encoding.UTF8, "application/json");
            var res = await Http.SendAsync(r);
            if (i < 1 && (int)res.StatusCode is 500 or 503) { await Task.Delay(1000); continue; }
            return res;
        }
    }

    // ---------- model fallback: free keys have a separate daily quota per model, and new models get overloaded ----------
    static readonly string[] Fallbacks =
    [
        "gemini-3-flash-preview", "gemini-3.5-flash-lite", "gemini-3.1-flash-lite",
        "gemini-3.6-flash", "gemini-3.5-flash", "gemma-4-26b-a4b-it", "gemma-4-31b-it",
        "gemini-2.5-flash", "gemini-2.5-flash-lite"
    ];
    static readonly Dictionary<string, DateTime> Cooldown = [];
    public static string LastModel = "";

    static async Task<string> Generate(string key, string model, JsonObject payload)
    {
        var chain = new[] { model }.Concat(Fallbacks).Where(m => m != "").Distinct()
            .Where(m => !Cooldown.TryGetValue(m, out var until) || until < DateTime.Now).ToList();
        if (chain.Count == 0) chain = [Fallbacks[0]];
        int lastCode = 0; string lastErr = "", lastBody = "";
        foreach (var m in chain)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{m}:generateContent")
                    { Content = new StringContent(ForModel(payload, m).ToJsonString(), Encoding.UTF8, "application/json") };
                    req.Headers.Add("x-goog-api-key", key);
                    var res = await Http.SendAsync(req, cts.Token);
                    var body = await res.Content.ReadAsStringAsync(cts.Token);
                    if (res.IsSuccessStatusCode) { LastModel = m; return body; }
                    lastCode = (int)res.StatusCode; lastErr = ErrorOf(body); lastBody = body;
                    // earlier turns may carry another model's thought signatures: drop them once and retry
                    if (lastCode == 400 && attempt == 0 && body.Contains("ignature")) { StripSignatures(payload); continue; }
                }
                catch (Exception ex) { lastCode = 503; lastErr = ex.Message; }
                break;
            }
            if (lastCode == 429 && !lastBody.Contains("prepayment", StringComparison.OrdinalIgnoreCase)) Cooldown[m] = DateTime.Now + RetryAfter(lastBody); // quota used up
            else if (lastCode is 500 or 503) Cooldown[m] = DateTime.Now.AddMinutes(5); // busy or timed out
            else if (lastCode == 404 || lastBody.Contains("prepayment", StringComparison.OrdinalIgnoreCase) || lastBody.Contains("Interactions API", StringComparison.OrdinalIgnoreCase))
                Cooldown[m] = DateTime.Now.AddHours(12); // model not usable on this key → try next model
            else Cooldown[m] = DateTime.Now.AddMinutes(5);
        }
        throw new Exception(lastCode == 429
            ? "Gemini's free limit is used up for now (it resets daily). Add billing to your key for more."
            : lastCode is 500 or 503 ? "Gemini is overloaded right now. Try again in a minute." : lastErr);
    }

    static void StripSignatures(JsonNode? n)
    {
        if (n is JsonObject o) { o.Remove("thoughtSignature"); foreach (var kv in o.ToList()) StripSignatures(kv.Value); }
        else if (n is JsonArray a) foreach (var x in a) StripSignatures(x);
    }

    // less hidden "thinking" = answers start sooner (Gemini 3 uses a level, 2.5 a token budget)
    static JsonObject ForModel(JsonObject payload, string model)
    {
        var p = payload.DeepClone().AsObject();
        JsonObject? thinking = model.StartsWith("gemini-3") && !model.Contains("lite") ? new() { ["thinkingLevel"] = "low" }
                             : model.StartsWith("gemini-2.5-flash") && !model.Contains("lite") ? new() { ["thinkingBudget"] = 512 } : null;
        if (thinking != null)
        {
            var gc = p["generationConfig"] as JsonObject ?? new JsonObject();
            gc["thinkingConfig"] = thinking;
            p["generationConfig"] = gc;
        }
        return p;
    }

    // free keys get "retry in 46.6s" (per-minute limit) or a long delay (daily limit): skip the model exactly that long
    static TimeSpan RetryAfter(string body)
    {
        var m = System.Text.RegularExpressions.Regex.Match(body, @"retry in ([\d.]+)s|""retryDelay"":\s*""(\d+)s""");
        double sec = m.Success && double.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value,
            System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 60;
        return TimeSpan.FromSeconds(Math.Clamp(sec + 2, 10, 12 * 3600));
    }

    // same as Generate(), but streams: onText gets each piece of the answer as it's written
    static async Task<JsonObject> GenerateStream(string key, string model, JsonObject payload, Action<string> onText)
    {
        var chain = new[] { model }.Concat(Fallbacks).Where(m => m != "").Distinct()
            .Where(m => !Cooldown.TryGetValue(m, out var until) || until < DateTime.Now).ToList();
        if (chain.Count == 0) chain = [Fallbacks[0]];
        int lastCode = 0; string lastErr = "", lastBody = "";
        foreach (var m in chain)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpResponseMessage res;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{m}:streamGenerateContent?alt=sse")
                    { Content = new StringContent(ForModel(payload, m).ToJsonString(), Encoding.UTF8, "application/json") };
                    req.Headers.Add("x-goog-api-key", key);
                    res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    if (!res.IsSuccessStatusCode)
                    {
                        var body = await res.Content.ReadAsStringAsync(cts.Token);
                        lastCode = (int)res.StatusCode; lastErr = ErrorOf(body); lastBody = body;
                        if (lastCode == 400 && attempt == 0 && body.Contains("ignature")) { StripSignatures(payload); continue; }
                        break;
                    }
                }
                catch (Exception ex) { lastCode = 503; lastErr = ex.Message; break; }
                LastModel = m;
                var parts = new JsonArray();
                using var reader = new StreamReader(await res.Content.ReadAsStreamAsync());
                while (await reader.ReadLineAsync() is string line)
                {
                    if (!line.StartsWith("data:")) continue;
                    foreach (var p in JsonNode.Parse(line[5..])?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [])
                    {
                        var po = p!.DeepClone().AsObject();
                        if (po["text"] is JsonValue tv && po["thought"] == null)
                        {
                            var txt = tv.GetValue<string>();
                            // glue text pieces into one part (keeping any thought signature that arrives with them)
                            if (parts.Count > 0 && parts[^1] is JsonObject last && last["text"] != null && last["functionCall"] == null && last["thought"] == null)
                            {
                                last["text"] = last["text"]!.GetValue<string>() + txt;
                                if (po["thoughtSignature"] != null) last["thoughtSignature"] = po["thoughtSignature"]!.DeepClone();
                            }
                            else parts.Add(po);
                            if (txt != "") onText(txt);
                        }
                        else parts.Add(po);
                    }
                }
                return new JsonObject { ["role"] = "model", ["parts"] = parts };
            }
            if (lastCode == 429 && !lastBody.Contains("prepayment", StringComparison.OrdinalIgnoreCase)) Cooldown[m] = DateTime.Now + RetryAfter(lastBody);
            else if (lastCode is 500 or 503) Cooldown[m] = DateTime.Now.AddMinutes(5);
            else if (lastCode == 404 || lastBody.Contains("prepayment", StringComparison.OrdinalIgnoreCase) || lastBody.Contains("Interactions API", StringComparison.OrdinalIgnoreCase))
                Cooldown[m] = DateTime.Now.AddHours(12);
            else Cooldown[m] = DateTime.Now.AddMinutes(5);
        }
        throw new Exception(lastCode == 429
            ? "Gemini's free limit is used up for now (it resets daily). Add billing to your key for more."
            : lastCode is 500 or 503 ? "Gemini is overloaded right now. Try again in a minute." : lastErr);
    }

    // chat turn with live text: loops through tool calls like Ask(), streaming every round
    public static async Task<string> AskStream(string key, string model, string system, JsonArray history, JsonArray tools,
                                               Func<string, JsonObject, Task<string>> exec, Action<string> onText)
    {
        for (int round = 0; round < 15; round++)
        {
            var payload = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
                ["contents"] = history.DeepClone(),
                ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = tools.DeepClone() })
            };
            var content = await GenerateStream(key, model, payload, onText);
            var parts = content["parts"]!.AsArray();
            if (parts.Count == 0) return "(no answer)";
            history.Add(content.DeepClone());
            var calls = parts.Where(p => p?["functionCall"] != null).Select(p => p!["functionCall"]!).ToList();
            if (calls.Count == 0)
                return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
            var responses = new JsonArray();
            foreach (var c in calls)
            {
                var name = c["name"]!.GetValue<string>();
                var result = await exec(name, c["args"]?.AsObject() ?? []);
                responses.Add(new JsonObject { ["functionResponse"] = new JsonObject { ["name"] = name, ["response"] = new JsonObject { ["result"] = result } } });
            }
            history.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }
        return "Done.";
    }
    // pick the newest Flash text model and newest Live (bidi) model the key can use
    public static async Task<(string text, string live)> PickModels(string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/models?pageSize=1000");
        req.Headers.Add("x-goog-api-key", key);
        var res = await SendRetry(req);
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new Exception(ErrorOf(body));

        var models = JsonNode.Parse(body)!["models"]!.AsArray()
            .Select(m => (name: m!["name"]!.GetValue<string>().Replace("models/", ""),
                          methods: m["supportedGenerationMethods"]?.AsArray().Select(x => x!.GetValue<string>()).ToList() ?? []))
            .ToList();

        static double Ver(string n)
        {
            var m = System.Text.RegularExpressions.Regex.Match(n, @"gemini-(\d+(?:\.\d+)?)");
            return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        }
        static double Rank(string n) => Ver(n) * 10 - (n.Contains("preview") || n.Contains("exp") ? 1 : 0);

        string[] preferredText = ["gemini-3-flash-preview", "gemini-3.5-flash-lite", "gemini-3.1-flash-lite", "gemini-3.6-flash", "gemini-3.5-flash", "gemma-4-26b-a4b-it", "gemma-4-31b-it", "gemini-2.5-flash"];
        var availText = models.Where(m => m.methods.Contains("generateContent")).Select(m => m.name).ToHashSet();
        var text = preferredText.FirstOrDefault(availText.Contains) ?? "gemini-3-flash-preview";

        string[] preferredLive = ["gemini-3.8-live", "gemini-3.8-live-extended-thinking", "gemini-3.5-live-translate-preview", "gemini-3.1-flash-live-preview", "gemini-2.5-flash-native-audio-latest"];
        var availLive = models.Where(m => m.methods.Contains("bidiGenerateContent")).Select(m => m.name).ToHashSet();
        var live = preferredLive.FirstOrDefault(availLive.Contains) ?? "";
        return (text, live);
    }

    // one user turn: loops through function calls until the model returns text
    public static async Task<string> Ask(string key, string model, string system, JsonArray history, JsonArray tools,
                                         Func<string, JsonObject, Task<string>> exec)
    {
        for (int round = 0; round < 15; round++)
        {
            var payload = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
                ["contents"] = history.DeepClone(),
                ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = tools.DeepClone() })
            };
            var body = await Generate(key, model, payload);

            var content = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?.AsObject();
            if (content == null) return "(no answer)";
            content["role"] = "model";
            history.Add(content.DeepClone()); // keep verbatim (preserves thought signatures)

            var parts = content["parts"]?.AsArray() ?? [];
            var calls = parts.Where(p => p?["functionCall"] != null).Select(p => p!["functionCall"]!).ToList();
            if (calls.Count == 0)
                return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();

            var responses = new JsonArray();
            foreach (var c in calls)
            {
                var name = c["name"]!.GetValue<string>();
                var result = await exec(name, c["args"]?.AsObject() ?? []);
                responses.Add(new JsonObject { ["functionResponse"] = new JsonObject { ["name"] = name, ["response"] = new JsonObject { ["result"] = result } } });
            }
            history.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }
        return "Done.";
    }

    // Google Search grounding (can't be mixed with function tools in one request, so it's its own call)
    public static async Task<string> Search(string key, string model, string query)
    {
        var payload = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = query }) }),
            ["tools"] = new JsonArray(new JsonObject { ["google_search"] = new JsonObject() })
        };
        var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{model}:generateContent")
        { Content = new StringContent(ForModel(payload, model).ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Add("x-goog-api-key", key);
        var res = await SendRetry(req);
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) return await WebResults(query); // grounding quota is small on free keys → free fallback
        var cand = JsonNode.Parse(body)?["candidates"]?[0];
        var text = string.Concat((cand?["content"]?["parts"]?.AsArray() ?? []).Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
        var sources = (cand?["groundingMetadata"]?["groundingChunks"]?.AsArray() ?? [])
            .Select(c => c?["web"]?["title"]?.GetValue<string>()).Where(t => t != null).Distinct().Take(3);
        return text.Length == 0 ? "No results." : text + (sources.Any() ? "\nSources: " + string.Join(", ", sources) : "");
    }

    // Bing RSS, then DuckDuckGo Lite – raw snippets the model answers from
    static async Task<string> WebResults(string query)
    {
        var q = Uri.EscapeDataString(query);
        try
        {
            var xml = System.Xml.Linq.XDocument.Parse(await Browser($"https://www.bing.com/search?q={q}&format=rss&setlang=en"));
            var items = xml.Descendants("item").Take(6)
                .Select(i => $"- {(string?)i.Element("title")}: {(string?)i.Element("description")} ({(string?)i.Element("link")})").ToList();
            if (items.Count > 0) return "Web results:\n" + string.Join("\n", items);
        }
        catch { }
        try
        {
            var html = await Browser($"https://lite.duckduckgo.com/lite/?q={q}");
            var snips = System.Text.RegularExpressions.Regex.Matches(html, @"class='result-snippet'>\s*(.*?)\s*</td>", System.Text.RegularExpressions.RegexOptions.Singleline)
                .Take(6).Select(m => "- " + System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, "<[^>]+>", ""))).ToList();
            if (snips.Count > 0) return "Web results:\n" + string.Join("\n", snips);
        }
        catch { }
        return "Web search is unavailable right now.";
    }

    static async Task<string> Browser(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130 Safari/537.36");
        var res = await SendRetry(req);
        return await res.Content.ReadAsStringAsync();
    }

    // one-shot image question (text chat "look at my screen")
    public static async Task<string> Vision(string key, string model, byte[] jpg, string question)
    {
        var payload = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(
                    new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(jpg) } },
                    new JsonObject { ["text"] = "This is the user's screen (normalized coordinate grid: 0,0 is top-left and 1000,1000 is bottom-right). A red ring marks their mouse pointer: words like this/here/that refer to what is under or next to it. If the question asks where to click, type, or interact, include the exact (x, y) center coordinates in 0..1000 range for each relevant button/input. " + question + " Answer briefly." })
            })
        };
        var body = await Generate(key, model, payload);
        var parts = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [];
        return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
    }

    // one-shot text prompt (translate etc.)
    public static async Task<string> Quick(string key, string model, string prompt)
    {
        var payload = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt }) })
        };
        var body = await Generate(key, model, payload);
        var parts = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [];
        return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
    }

    public static string ErrorOf(string body)
    {
        try { return JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() ?? body; } catch { return body; }
    }
}

// ---------- Gemini Live (real-time voice over WebSocket) ----------
sealed class LiveSession : IDisposable
{
    ClientWebSocket _ws = new();
    readonly SemaphoreSlim _send = new(1, 1);
    readonly CancellationTokenSource _cts = new();
    WaveInEvent? _mic;
    WaveOutEvent? _out;
    BufferedWaveProvider? _buf;

    public event Action<string>? UserText, ModelText, Status;
    public event Action? TurnDone, Closed;
    public event Action<float>? Level, OutLevel;
    public Func<string, JsonObject, Task<string>>? Exec;
    public DateTime LastActivity = DateTime.Now;
    public bool Speaking => (_buf != null && _buf.BufferedDuration.TotalMilliseconds > 20) || Environment.TickCount64 < _speakingUntil;
    long _speakingUntil; // covers Windows mixer + Bluetooth speaker delay after the buffer empties
    int _tailMs = 170;   // ~170 ms on laptop/wired speakers, ~320 ms on Bluetooth
    bool _drop;          // after an interrupt: discard the rest of the current model reply
    int _loud;           // consecutive mic chunks that sound like the user while the model is speaking
    public bool Paused;  // session stays open, mic audio isn't sent
    long _muteUntil;     // ignore the mic briefly (our own start chime)
    public void MuteMic(int ms) => _muteUntil = Environment.TickCount64 + ms;
    public event Action? BargedIn;

    // ---- interruption-aware listening (laptop speakers + Bluetooth) ----
    // Keep sending clean 16 kHz silence while Gemini speaks so its server VAD stays primed for your very first word,
    // boost quiet laptop mics automatically, and keep 1 lead-in chunk so barge-in never clips your first syllable.
    static readonly string Silence100ms = Convert.ToBase64String(new byte[3200]);
    static float _echoK = 0.65f;  // mic level per unit of playback level (learned, kept for the app's lifetime)
    static float _noise = 0.008f; // background level when nobody talks
    static float _micGain = 2.4f; // auto-gain for quiet laptop mic arrays (1x..4.8x)
    readonly Queue<(long at, float lvl)> _outHist = new();
    readonly Queue<byte[]> _bargeChunks = new();
    byte[]? _leadChunk;
    Meter? _meter;

    static string BoostBase64(ReadOnlySpan<byte> pcm, float g)
    {
        if (g <= 1.05f) return Convert.ToBase64String(pcm);
        var buf = new byte[pcm.Length];
        for (int i = 0; i + 1 < pcm.Length; i += 2)
        {
            int v = (int)(BitConverter.ToInt16(pcm.Slice(i, 2)) * g);
            short s = (short)Math.Clamp(v, short.MinValue, short.MaxValue);
            buf[i] = (byte)s; buf[i + 1] = (byte)(s >> 8);
        }
        return Convert.ToBase64String(buf);
    }

    float RecentOutPeak()
    {
        long cutoff = Environment.TickCount64 - (_tailMs + 160);
        float max = 0;
        lock (_outHist)
        {
            while (_outHist.Count > 0 && _outHist.Peek().at < cutoff) _outHist.Dequeue();
            foreach (var x in _outHist) if (x.lvl > max) max = x.lvl;
        }
        return max;
    }

    static bool IsBluetoothSpeaker()
    {
        try
        {
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var dev = en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            var n = (dev.FriendlyName ?? "") + " " + (dev.DeviceFriendlyName ?? "");
            return n.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Headset", StringComparison.OrdinalIgnoreCase)
                || (!n.Contains("Realtek", StringComparison.OrdinalIgnoreCase) && !n.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !n.Contains("Internal", StringComparison.OrdinalIgnoreCase) && !n.Contains("Speakers (", StringComparison.OrdinalIgnoreCase));
        }
        catch { return true; }
    }

    // stop Gemini mid-sentence (tap orb, double-tap Alt, or talking over it)
    public void Interrupt(bool voiceBarge = false)
    {
        _drop = true; _dropAt = DateTime.Now;
        _speakingUntil = 0;
        if (!voiceBarge) MuteMic(_tailMs); // manual tap/hotkey: swallow any audio still in the Bluetooth/Windows buffer
        lock (_outHist) _outHist.Clear();
        _buf?.ClearBuffer();
        if (_meter != null) _meter.Gain = 1;
    }
    DateTime _dropAt;

    // voice fallbacks if the main Live model is busy / out of quota
    static readonly string[] LiveFallbacks =
    [
        "gemini-3.8-live", "gemini-3.8-live-extended-thinking",
        "gemini-3.5-live-translate-preview", "gemini-3.1-flash-live-preview",
        "gemini-2.5-flash-native-audio-latest"
    ];
    string _key = "", _system = "";
    public string Voice = "";   // prebuilt voice name, "" = model default
    JsonArray _tools = [];
    string? _handle;          // session resumption handle: lets a dropped call continue where it left off
    bool _disposed;
    public string Model { get; private set; } = "";

    public async Task Start(string key, string model, string system, JsonArray tools)
    {
        _key = key; _system = system; _tools = tools;
        string err = "Live session rejected";
        foreach (var m in new[] { model }.Concat(LiveFallbacks).Distinct())
        {
            var (ok, e) = await Connect(m);
            if (ok) { err = ""; break; }
            err = e;
        }
        if (err != "") throw new Exception(err);

        _tailMs = IsBluetoothSpeaker() ? 320 : 170;
        _buf = new BufferedWaveProvider(new WaveFormat(24000, 16, 1), TimeSpan.FromSeconds(90)) { DiscardOnBufferOverflow = true };
        _out = new WaveOutEvent { BufferMilliseconds = 60, NumberOfBuffers = 2 };
        _meter = new Meter(_buf, l =>
        {
            long now = Environment.TickCount64;
            if (l > 0.008f)
            {
                _speakingUntil = now + _tailMs;
                lock (_outHist)
                {
                    _outHist.Enqueue((now, l));
                    while (_outHist.Count > 40) _outHist.Dequeue();
                }
            }
            OutLevel?.Invoke(l);
        });
        _out.Init(_meter); _out.Play();

        _mic = new WaveInEvent { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 100 };
        _mic.DataAvailable += OnMic;
        _mic.StartRecording();

        _ = Task.Run(ReceiveLoop);
    }

    // open a socket + send setup; resumes the previous conversation when we have a handle
    async Task<(bool ok, string err)> Connect(string model)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("x-goog-api-key", _key);
        try
        {
            using var to = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            to.CancelAfter(TimeSpan.FromSeconds(12));
            await ws.ConnectAsync(new Uri("wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent"), to.Token);
            var old = _ws; _ws = ws;
            try { old.Abort(); old.Dispose(); } catch { }
            bool textOnly = model.Contains("transcribe", StringComparison.OrdinalIgnoreCase);
            var genCfg = new JsonObject { ["responseModalities"] = new JsonArray(textOnly ? "TEXT" : "AUDIO") };
            if (Voice != "" && !textOnly)
                genCfg["speechConfig"] = new JsonObject { ["voiceConfig"] = new JsonObject { ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = Voice } } };
            if (model.Contains("extended-thinking", StringComparison.OrdinalIgnoreCase))
                genCfg["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };

            await Send(new JsonObject
            {
                ["setup"] = new JsonObject
                {
                    ["model"] = "models/" + model,
                    ["generationConfig"] = genCfg,
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = _system }) },
                    ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = _tools.DeepClone() }),
                    ["inputAudioTranscription"] = new JsonObject(),
                    ["outputAudioTranscription"] = new JsonObject(),
                    ["sessionResumption"] = _handle != null ? new JsonObject { ["handle"] = _handle } : new JsonObject(),
                    // your speech interrupts Gemini; a short pause (or a breath) doesn't end your turn
                    ["realtimeInputConfig"] = new JsonObject
                    {
                        ["automaticActivityDetection"] = new JsonObject
                        {
                            ["startOfSpeechSensitivity"] = "START_SENSITIVITY_HIGH",
                            ["endOfSpeechSensitivity"] = "END_SENSITIVITY_LOW",
                            ["prefixPaddingMs"] = 300,
                            ["silenceDurationMs"] = 750
                        },
                        ["activityHandling"] = "START_OF_ACTIVITY_INTERRUPTS"
                    },
                    ["contextWindowCompression"] = new JsonObject { ["slidingWindow"] = new JsonObject() } // long chats don't hit the context limit
                }
            });
            var first = await Receive(to.Token);
            if (first?["setupComplete"] == null) return (false, ws.CloseStatusDescription ?? "Live session rejected");
            Model = model;
            return (true, "");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    // health check: can voice connect? (setup only — no mic, no audio, closed right away)
    public static async Task<(bool ok, string model, string err)> Probe(string key, string model)
    {
        var s = new LiveSession { _key = key, _system = "test", _tools = [] };
        string mainErr = "";
        try
        {
            foreach (var m in new[] { model }.Concat(LiveFallbacks).Distinct())
            {
                var (ok, err) = await s.Connect(m);
                if (ok) return (true, m, "");
                if (m == model) mainErr = err;
            }
            return (false, "", mainErr == "" ? "rejected" : mainErr);
        }
        finally { s.Dispose(); }
    }

    // the server drops long sessions (and networks blip): reconnect quietly and carry on
    async Task<bool> Reconnect()
    {
        for (int i = 0; i < 3 && !_disposed; i++)
        {
            Status?.Invoke("One sec, reconnecting…");
            await Task.Delay(i == 0 ? 300 : 1500 * i);
            if (_disposed) return false;
            var (ok, _) = await Connect(Model);
            if (!ok && _handle != null) { _handle = null; (ok, _) = await Connect(Model); } // handle expired: fresh session
            if (ok) { _buf?.ClearBuffer(); _drop = false; Status?.Invoke(""); return true; }
        }
        return false;
    }

    void OnMic(object? s, WaveInEventArgs e)
    {
        // RMS level for the orb animation + auto-gain
        double sum = 0; int n = e.BytesRecorded / 2;
        for (int i = 0; i < e.BytesRecorded; i += 2) { short v = BitConverter.ToInt16(e.Buffer, i); sum += v * v; }
        double rms = Math.Sqrt(sum / Math.Max(1, n));
        var level = (float)Math.Min(1, rms / 6000);
        Level?.Invoke(level);
        if (Paused) return;
        if (Environment.TickCount64 < _muteUntil)
        {
            _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Silence100ms, ["mimeType"] = "audio/pcm;rate=16000" } } });
            return;
        }

        if (Speaking)
        {
            float outPeak = RecentOutPeak();
            float echo = _echoK * outPeak;
            float bar = Math.Max(_noise * 3.2f + 0.024f, echo * 2.0f + 0.032f);
            if (level <= bar)
            {
                // only learn echo when sound looks like speaker bleed (not a brief word from you)
                if (outPeak > 0.03f && level > _noise * 1.5f && level < echo * 1.6f + 0.04f)
                {
                    float r = Math.Clamp(level / outPeak, 0.08f, 1.8f);
                    _echoK += (r - _echoK) * (r > _echoK ? 0.10f : 0.02f);
                }
                _loud = Math.Max(0, _loud - 1);
                if (_loud == 0)
                {
                    _bargeChunks.Clear();
                    _leadChunk = e.Buffer.AsSpan(0, e.BytesRecorded).ToArray();
                    if (_meter != null) _meter.Gain = 1;
                }
                // keep Gemini's server VAD fed with clean silence so your next turn starts instantaneously
                _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Silence100ms, ["mimeType"] = "audio/pcm;rate=16000" } } });
                return;
            }
            if (_loud == 0 && _leadChunk != null) { _bargeChunks.Enqueue(_leadChunk); _leadChunk = null; }
            _loud++;
            _bargeChunks.Enqueue(e.Buffer.AsSpan(0, e.BytesRecorded).ToArray());
            while (_bargeChunks.Count > 4) _bargeChunks.Dequeue();
            if (_meter != null) _meter.Gain = 0.25f; // first sign of you: Gemini gets quieter right away
            if (_loud < 3)                           // ~300 ms clearly louder than the speaker = real barge-in
            {
                _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Silence100ms, ["mimeType"] = "audio/pcm;rate=16000" } } });
                return;
            }
            _loud = 0;
            Interrupt(voiceBarge: true);
            BargedIn?.Invoke();
            while (_bargeChunks.Count > 0)
            {
                var pre = _bargeChunks.Dequeue();
                _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = BoostBase64(pre, _micGain), ["mimeType"] = "audio/pcm;rate=16000" } } });
            }
            return;
        }
        _bargeChunks.Clear();
        _leadChunk = null;
        _loud = 0;
        // room noise floor: falls fast, rises slowly (speech doesn't drag it up)
        _noise += (level - _noise) * (level < _noise ? 0.1f : 0.005f);
        bool speech = rms > Math.Max(85, _noise * 6000 * 2.0);
        if (speech) _micGain = (float)(_micGain * 0.85 + Math.Clamp(2800 / rms, 1.0, 4.8) * 0.15);
        var b64 = BoostBase64(e.Buffer.AsSpan(0, e.BytesRecorded), speech ? _micGain : 1f);
        _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = b64, ["mimeType"] = "audio/pcm;rate=16000" } } });
    }

    // screen share: one JPEG frame as realtime video input
    public Task SendFrame(byte[] jpg) => Send(new JsonObject
    {
        ["realtimeInput"] = new JsonObject { ["video"] = new JsonObject { ["data"] = Convert.ToBase64String(jpg), ["mimeType"] = "image/jpeg" } }
    });

    // a short text note to the model mid-session (e.g. "sharing stopped")
    public Task SendText(string text) => Send(new JsonObject
    {
        ["realtimeInput"] = new JsonObject { ["text"] = text }
    });

    async Task ReceiveLoop()
    {
        while (!_disposed)
        {
            try
            {
                while (_ws.State == WebSocketState.Open)
                {
                    var msg = await Receive(_cts.Token);
                    if (msg == null) break;
                    LastActivity = DateTime.Now;
                    // safety: never stay muted if the server didn't confirm the interrupt
                    if (_drop && (DateTime.Now - _dropAt).TotalSeconds > 4) _drop = false;

                    if (msg["sessionResumptionUpdate"] is JsonObject ru && ru["resumable"]?.GetValue<bool>() == true && ru["newHandle"]?.GetValue<string>() is string h)
                        _handle = h;
                    if (msg["goAway"] != null) break; // server is about to close: reconnect now instead of mid-sentence

                    if (msg["serverContent"] is JsonObject sc)
                {
                    if (sc["interrupted"]?.GetValue<bool>() == true) { _buf?.ClearBuffer(); _drop = false; }
                    if (sc["inputTranscription"]?["text"]?.GetValue<string>() is string ut) UserText?.Invoke(ut);
                    if (!_drop && sc["outputTranscription"]?["text"]?.GetValue<string>() is string mt) ModelText?.Invoke(mt);
                    foreach (var p in sc["modelTurn"]?["parts"]?.AsArray() ?? [])
                        if (!_drop && p?["inlineData"]?["data"]?.GetValue<string>() is string audio)
                        {
                            var bytes = Convert.FromBase64String(audio);
                            _buf?.AddSamples(bytes, 0, bytes.Length);
                        }
                    if (sc["turnComplete"]?.GetValue<bool>() == true) { _drop = false; TurnDone?.Invoke(); }
                }
                else if (msg["toolCall"]?["functionCalls"] is JsonArray calls && Exec != null)
                {
                    var responses = new JsonArray();
                    foreach (var c in calls)
                    {
                        var name = c!["name"]!.GetValue<string>();
                        var result = await Exec(name, c["args"]?.AsObject() ?? []);
                        responses.Add(new JsonObject { ["id"] = c["id"]?.GetValue<string>(), ["name"] = name, ["response"] = new JsonObject { ["result"] = result } });
                    }
                    await Send(new JsonObject { ["toolResponse"] = new JsonObject { ["functionResponses"] = responses } });
                }
                }
            }
            catch { }
            if (_disposed || !await Reconnect()) break;
        }
        if (!_disposed) Closed?.Invoke();
    }

    async Task<JsonNode?> Receive(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await _ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
            if (r.EndOfMessage) break;
        }
        return JsonNode.Parse(ms.ToArray()); // server sends JSON as text or binary frames
    }

    async Task Send(JsonObject o)
    {
        if (_ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(o.ToJsonString());
        await _send.WaitAsync();
        try { await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token); }
        catch { }
        finally { _send.Release(); }
    }

    public void Dispose()
    {
        _disposed = true;
        try { _mic?.StopRecording(); _mic?.Dispose(); } catch { }
        try { _out?.Stop(); _out?.Dispose(); } catch { }
        try { _cts.Cancel(); _ws.Abort(); _ws.Dispose(); } catch { }
    }

    // passes playback audio through and reports its loudness (orb follows Gemini's voice)
    sealed class Meter(IWaveProvider src, Action<float> report) : IWaveProvider
    {
        public float Gain = 1;  // Gemini's voice dips while you start to talk
        float _g = 1;
        public WaveFormat WaveFormat => src.WaveFormat;
        public int Read(Span<byte> buffer)
        {
            int r = src.Read(buffer);
            double sum = 0; int n = r / 2;
            for (int i = 0; i + 1 < r; i += 2)
            {
                short v = BitConverter.ToInt16(buffer.Slice(i, 2));
                // glide toward the target gain (no clicks)
                _g += (Gain - _g) * 0.004f;
                short scaled = _g < 0.999f ? (short)(v * _g) : v;
                if (_g < 0.999f) BitConverter.TryWriteBytes(buffer.Slice(i, 2), scaled);
                sum += scaled * scaled; // report actual speaker loudness (after gain dip)
            }
            report((float)Math.Min(1, Math.Sqrt(sum / Math.Max(1, n)) / 5000));
            return r;
        }
    }
}
