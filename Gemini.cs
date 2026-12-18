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
    public string NebiusKeyEnc { get; set; } = "";
    public string ExaKeyEnc { get; set; } = "";
    public string TextModel { get; set; } = "";
    public string LiveModel { get; set; } = "";
    public string UiModel { get; set; } = "zai-org/GLM-5.4";
    public bool WakeWord { get; set; } = true;
    public bool Lyrics { get; set; } = true;
    public bool AiEnabled { get; set; } = true;
    public Dictionary<string, string> Perms { get; set; } = [];
    public bool RemoteOn { get; set; }
    public string RemoteTokenEnc { get; set; } = "";
    public bool Brief { get; set; } = true;
    public string LastBrief { get; set; } = "";
    public string Accent { get; set; } = "";
    public string PillStyle { get; set; } = "Black";
    public string Hotkey { get; set; } = "Alt";
    public int Screen { get; set; }
    public bool StartWithWindows { get; set; } = true;
    public string UpdateRepo { get; set; } = "";
    public string LastUpdateCheck { get; set; } = "";
    public List<string> MutedApps { get; set; } = [];
    public bool Onboarded { get; set; }
    public string TermsAcceptedVersion { get; set; } = "";
    public DateTime? TermsAcceptedAtUtc { get; set; }
    public DateTime? DndUntil { get; set; }          // island Do Not Disturb (DateTime.MaxValue = until turned off)
    public string NotifMode { get; set; } = "Popups"; // Popups · Silent · Off
    public bool HoldWhenBusy { get; set; } = true;     // pop-ups wait while you type, watch full screen or are on a call
    public string VoiceView { get; set; } = "Small";  // Small (dot + caption) · Full (orb panel)
    public string Voice { get; set; } = "";           // Gemini's voice: "" = default, Aoede, Puck, Kore, Charon
    public string ReplyStyle { get; set; } = "Friendly"; // Friendly (ultra-short) · Detailed (explanatory) · Silent (actions without replying)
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

    // Nebius Token Factory key (DPAPI encrypted, with local NEBIUS_API_KEY env / .env fallback)
    [System.Text.Json.Serialization.JsonIgnore]
    public string NebiusKey
    {
        get
        {
            try
            {
                if (NebiusKeyEnc != "")
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(NebiusKeyEnc), null, DataProtectionScope.CurrentUser));
            }
            catch { }
            var env = Environment.GetEnvironmentVariable("NEBIUS_API_KEY");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            foreach (var dir in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory(), Path.GetDirectoryName(FilePath) ?? "" })
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var p = Path.Combine(dir, ".env");
                if (!File.Exists(p)) continue;
                try
                {
                    foreach (var line in File.ReadAllLines(p))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("NEBIUS_API_KEY=", StringComparison.OrdinalIgnoreCase))
                            return t["NEBIUS_API_KEY=".Length..].Trim().Trim('"', '\'');
                    }
                }
                catch { }
            }
            return "";
        }
        set => NebiusKeyEnc = value == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }

    // Exa API key (DPAPI encrypted, with local EXA_API_KEY env / .env fallback)
    [System.Text.Json.Serialization.JsonIgnore]
    public string ExaKey
    {
        get
        {
            try
            {
                if (ExaKeyEnc != "")
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ExaKeyEnc), null, DataProtectionScope.CurrentUser));
            }
            catch { }
            var env = Environment.GetEnvironmentVariable("EXA_API_KEY");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            foreach (var dir in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory(), Path.GetDirectoryName(FilePath) ?? "" })
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var p = Path.Combine(dir, ".env");
                if (!File.Exists(p)) continue;
                try
                {
                    foreach (var line in File.ReadAllLines(p))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("EXA_API_KEY=", StringComparison.OrdinalIgnoreCase))
                            return t["EXA_API_KEY=".Length..].Trim().Trim('"', '\'');
                    }
                }
                catch { }
            }
            return "";
        }
        set => ExaKeyEnc = value == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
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

// ---------- Exa Live Semantic Search & Content Extraction (https://api.exa.ai) ----------
static class ExaClient
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public sealed record ExaResult(string Title, string Url, string PublishedDate, List<string> Highlights);

    public static async Task<List<ExaResult>> SearchAsync(string apiKey, string query, string? objective = null)
    {
        var list = new List<ExaResult>();
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(query)) return list;

        var body = new JsonObject
        {
            ["query"] = query.Trim(),
            ["type"] = "auto",
            ["contents"] = new JsonObject { ["highlights"] = true }
        };
        if (!string.IsNullOrWhiteSpace(objective))
            body["objective"] = objective.Trim();

        var req = new HttpRequestMessage(HttpMethod.Post, "https://api.exa.ai/search")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", apiKey.Trim());

        var res = await Http.SendAsync(req);
        var json = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new Exception($"Exa search ({(int)res.StatusCode}): {json[..Math.Min(220, json.Length)]}");

        var results = JsonNode.Parse(json)?["results"]?.AsArray();
        if (results == null) return list;
        foreach (var r in results)
        {
            var title = r?["title"]?.GetValue<string>() ?? "";
            var url = r?["url"]?.GetValue<string>() ?? "";
            var date = r?["publishedDate"]?.GetValue<string>() ?? "";
            var hls = new List<string>();
            if (r?["highlights"] is JsonArray ha)
                foreach (var h in ha)
                    if (h?.GetValue<string>() is string hs && !string.IsNullOrWhiteSpace(hs))
                        hls.Add(hs.Trim());
            if (!string.IsNullOrWhiteSpace(url))
                list.Add(new ExaResult(title, url, date, hls));
        }
        return list;
    }

    public static async Task<string> SearchTextAsync(string apiKey, string query, string? objective = null, int maxItems = 6)
    {
        var items = await SearchAsync(apiKey, query, objective);
        if (items.Count == 0) return "No results found via Exa.";
        var sb = new StringBuilder();
        foreach (var it in items.Take(maxItems))
        {
            sb.AppendLine($"### {it.Title}");
            sb.AppendLine($"URL: {it.Url}" + (string.IsNullOrWhiteSpace(it.PublishedDate) ? "" : $" | Published: {it.PublishedDate}"));
            foreach (var h in it.Highlights.Take(3))
                sb.AppendLine(h.Length > 700 ? h[..700] + "…" : h);
            sb.AppendLine();
        }
        return sb.ToString().Trim();
    }

    public static async Task<string> GetContentsTextAsync(string apiKey, IEnumerable<string> urls, bool fullText = false)
    {
        var urlArr = new JsonArray();
        foreach (var u in urls.Where(u => !string.IsNullOrWhiteSpace(u)).Take(5))
            urlArr.Add(u.Trim());
        if (urlArr.Count == 0) return "No valid URLs provided.";

        var body = new JsonObject
        {
            ["urls"] = urlArr,
            [fullText ? "text" : "highlights"] = true
        };
        var req = new HttpRequestMessage(HttpMethod.Post, "https://api.exa.ai/contents")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", apiKey.Trim());

        var res = await Http.SendAsync(req);
        var json = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new Exception($"Exa contents ({(int)res.StatusCode}): {json[..Math.Min(220, json.Length)]}");

        var root = JsonNode.Parse(json);
        var results = root?["results"]?.AsArray();
        if (results == null || results.Count == 0) return "No content extracted from those URLs.";

        var sb = new StringBuilder();
        foreach (var r in results)
        {
            var title = r?["title"]?.GetValue<string>() ?? "";
            var url = r?["url"]?.GetValue<string>() ?? "";
            sb.AppendLine($"### {title} ({url})");
            var txt = r?["text"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(txt))
                sb.AppendLine(txt.Length > 2400 ? txt[..2400] + "…" : txt);
            else if (r?["highlights"] is JsonArray ha)
                foreach (var h in ha)
                    if (h?.GetValue<string>() is string hs) sb.AppendLine(hs.Trim());
            sb.AppendLine();
        }
        return sb.ToString().Trim();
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

    // ---------- 5-model circular fallback loop ----------
    static readonly string[] Fallbacks =
    [
        "gemini-4-hydrogen",
        "gemini-3.8-flash",
        "gemini-3.5-flash",
        "gemini-3.5-flash-lite",
        "gemini-3.6-flash"
    ];
    static readonly string[] LightFallbacks =
    [
        "gemini-3.8-flash",
        "gemini-3.5-flash",
        "gemini-3.5-flash-lite",
        "gemini-3.6-flash",
        "gemini-4-hydrogen"
    ];
    static readonly string[] UiFallbacks =
    [
        "gemini-4-hydrogen",
        "gemini-3.8-flash",
        "gemini-3.5-flash",
        "gemini-3.5-flash-lite",
        "gemini-3.6-flash"
    ];
    static int _uiLoopIdx;
    static readonly Dictionary<string, DateTime> Cooldown = [];
    public static string LastModel = "";

    static List<string> ModelChain(string model, bool light)
    {
        var baseChain = light ? LightFallbacks : Fallbacks;
        var primary = light && model.StartsWith("gemini-4", StringComparison.OrdinalIgnoreCase) ? "" : model;
        var chain = new[] { primary }.Concat(baseChain).Where(m => m != "").Distinct()
            .Where(m => !Cooldown.TryGetValue(m, out var until) || until < DateTime.Now).ToList();
        return chain.Count == 0 ? [baseChain[0]] : chain;
    }

    static async Task<string> Generate(string key, string model, JsonObject payload, bool light = false, bool minimal = false)
    {
        var chain = ModelChain(model, light);
        int lastCode = 0; string lastErr = "", lastBody = "";
        foreach (var m in chain)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{m}:generateContent")
                    { Content = new StringContent(ForModel(payload, m, minimal).ToJsonString(), Encoding.UTF8, "application/json") };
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

    // less hidden "thinking" = answers start sooner & use fewer tokens (Gemini 4/3 use a level, 2.5 a token budget)
    static JsonObject ForModel(JsonObject payload, string model, bool minimal = false, bool richThinking = false)
    {
        var p = payload.DeepClone().AsObject();
        var level = minimal ? "minimal" : richThinking ? "medium" : "low";
        JsonObject? thinking = model.StartsWith("gemini-4") ? new() { ["thinkingLevel"] = level }
                             : model.StartsWith("gemini-3") && !model.Contains("lite") ? new() { ["thinkingLevel"] = level }
                             : model.StartsWith("gemini-2.5") && !model.Contains("lite") ? new() { ["thinkingBudget"] = minimal ? 0 : richThinking ? 2048 : 512 } : null;
        if (thinking != null)
        {
            var gc = p["generationConfig"] as JsonObject ?? new JsonObject();
            gc["thinkingConfig"] = thinking;
            p["generationConfig"] = gc;
        }
        return p;
    }

    // free/tight-quota keys get "retry in 46.6s" (per-minute limit) or daily/monthly exhaustion: cool down appropriately so we stay on 3.x fallbacks
    static TimeSpan RetryAfter(string body)
    {
        var m = System.Text.RegularExpressions.Regex.Match(body, @"retry in ([\d.]+)s|""retryDelay"":\s*""(\d+)s""");
        if (m.Success && double.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value,
            System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v))
            return TimeSpan.FromSeconds(Math.Clamp(v + 2, 10, 12 * 3600));
        if (body.Contains("PerDay", StringComparison.OrdinalIgnoreCase) || body.Contains("daily", StringComparison.OrdinalIgnoreCase)
            || body.Contains("PerMonth", StringComparison.OrdinalIgnoreCase) || body.Contains("monthly", StringComparison.OrdinalIgnoreCase)
            || body.Contains("limit: 0", StringComparison.OrdinalIgnoreCase))
            return TimeSpan.FromHours(6);
        return TimeSpan.FromSeconds(60);
    }

    static string CapResult(string s) => s.Length <= 6000 ? s : s[..6000] + "\n…(truncated for token efficiency)";

    public const string NebiusBase = "https://api.studio.nebius.com/v1";
    public const string NebiusDefaultModel = "zai-org/GLM-5.4";
    static readonly string[] NebiusFallbacks = ["zai-org/GLM-5.4", "deepseek-ai/DeepSeek-V4.1-Flash-1017-fast", "zai-org/GLM-5.3-Flash"];

    // Text requests opt in explicitly. No model key or endpoint is accepted from generated UI.
    internal static string? GatewayModel =>
        Environment.GetEnvironmentVariable("ISLAND_OPENUI_GATEWAY_MODEL")?.Trim();
    internal static bool GatewaySelected => !string.IsNullOrWhiteSpace(GatewayModel);

    static async Task<string> GenerateChatUiStream(
        string credential,
        string model,
        string systemPrompt,
        string userPrompt,
        Action<string> onChunk,
        Action<string>? onModelTry = null, CancellationToken cancellationToken = default, bool gateway = false)
    {
        var provider = gateway ? "OpenUI Gateway" : "Nebius";
        var endpoint = gateway ? "https://api.thesys.dev/v1" : NebiusBase;
        var primary = string.IsNullOrWhiteSpace(model) || !model.Contains('/') ? NebiusDefaultModel : model;
        var candidates = gateway ? new List<string> { model } : new[] { primary }.Concat(NebiusFallbacks).Distinct().ToList();
        Exception? lastEx = null;

        foreach (var m in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested(); onModelTry?.Invoke(m);
            var payload = new JsonObject
            {
                ["model"] = m,
                ["stream"] = true,
                ["temperature"] = 0.25,
                ["max_tokens"] = 12288,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
                    new JsonObject { ["role"] = "user", ["content"] = userPrompt }
                )
            };
            if (!gateway && m.StartsWith("zai-org/GLM", StringComparison.OrdinalIgnoreCase))
                payload["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false };

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); cts.CancelAfter(TimeSpan.FromSeconds(65));
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/chat/completions")
                {
                    Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
                };
                req.Headers.Add("Authorization", $"Bearer {credential}");

                using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                if (!res.IsSuccessStatusCode)
                {
                    lastEx = new Exception($"{provider} request failed ({(int)res.StatusCode}).");
                    continue;
                }

                LastModel = m;
                var full = new StringBuilder();
                using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(cts.Token));
                while (await reader.ReadLineAsync(cts.Token) is string line)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var json = line[5..].Trim();
                    if (json is "" or "[DONE]") continue;
                    try
                    {
                        var node = JsonNode.Parse(json);
                        if (node?["error"] != null) throw new InvalidDataException($"{provider} interrupted the widget stream.");
                        var txt = node?["choices"]?[0]?["delta"]?["content"]?.GetValue<string>();
                        if (!string.IsNullOrEmpty(txt))
                        {
                            full.Append(txt);
                            onChunk(txt);
                        }
                    }
                    catch (JsonException) { /* Ignore malformed SSE keep-alives. */ }
                }
                if (full.Length > 0) return full.ToString();
                lastEx = new Exception($"{provider} returned an empty OpenUI stream.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; } catch (Exception ex) { lastEx = ex; }
        }
        throw lastEx ?? new Exception("Nebius OpenUI generation failed.");
    }

    // Dedicated UI generator: tries Nebius (zai-org/GLM-5.4 → DeepSeek-V4.1-Flash) first when configured,
    // then falls back to circular Gemini 5-model loop:
    // gemini-4-hydrogen → gemini-3.8-flash → gemini-3.5-flash → gemini-3.5-flash-lite → gemini-3.6-flash
    public static async Task<string> GenerateOpenUiStream(
        string key,
        string preferredModel,
        string systemPrompt,
        string userPrompt,
        byte[]? screenJpeg,
        bool useWebSearch,
        Action<string> onChunk,
        Action<string>? onModelTry = null,
        string? nebiusKey = null, CancellationToken cancellationToken = default)
    {
        if (screenJpeg == null && GatewaySelected)
        {
            var token = Environment.GetEnvironmentVariable("THESYS_API_KEY");
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("OpenUI Gateway is selected but its credential is missing.");
            return await GenerateChatUiStream(token, GatewayModel!, systemPrompt, userPrompt, onChunk,
                onModelTry, cancellationToken, gateway: true);
        }
        if (!string.IsNullOrWhiteSpace(nebiusKey) && screenJpeg == null)
        {
            try
            {
                var nebModel = !string.IsNullOrWhiteSpace(preferredModel) && preferredModel.Contains('/')
                    ? preferredModel
                    : NebiusDefaultModel;
                return await GenerateChatUiStream(nebiusKey, nebModel, systemPrompt, userPrompt, onChunk, onModelTry, cancellationToken);
            }
            catch
            {
                // seamlessly fall back to Gemini loop if Nebius is temporarily unavailable
                if (cancellationToken.IsCancellationRequested || string.IsNullOrWhiteSpace(key)) throw;
            }
        }
        // Build circular ring starting at current loop pointer (or preferredModel if manually overridden via /ui-model)
        int start = Array.IndexOf(UiFallbacks, preferredModel);
        if (start < 0 || preferredModel == UiFallbacks[0]) start = _uiLoopIdx % UiFallbacks.Length;

        var ring = new List<string>(UiFallbacks.Length);
        for (int i = 0; i < UiFallbacks.Length; i++)
            ring.Add(UiFallbacks[(start + i) % UiFallbacks.Length]);
        if (!string.IsNullOrWhiteSpace(preferredModel) && !ring.Contains(preferredModel))
            ring.Insert(0, preferredModel);

        int lastCode = 0; string lastErr = "", lastBody = "";
        // Up to 2 full loops through the 5-model ring (skips cooled-down models on round 1; retries soonest on round 2)
        for (int round = 0; round < 2; round++)
        {
            var candidates = round == 0
                ? ring.Where(m => !Cooldown.TryGetValue(m, out var until) || until < DateTime.Now).ToList()
                : ring.OrderBy(m => Cooldown.GetValueOrDefault(m)).ToList();
            if (candidates.Count == 0)
            {
                if (round == 0) continue;
                candidates = ring;
            }

            foreach (var m in candidates)
            {
                bool richThink = !m.Contains("lite", StringComparison.OrdinalIgnoreCase);
                cancellationToken.ThrowIfCancellationRequested(); onModelTry?.Invoke(m);

                // Try with Google Search first when requested; on HTTP 400 retry same model without tools
                for (int pass = 0; pass < 2; pass++)
                {
                    bool attachSearch = useWebSearch && pass == 0;
                    if (pass == 1 && !useWebSearch) break;

                    var parts = new JsonArray(new JsonObject { ["text"] = userPrompt });
                    if (screenJpeg is { Length: > 0 })
                        parts.Add(new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(screenJpeg) } });

                    var payload = new JsonObject
                    {
                        ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = systemPrompt }) },
                        ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = parts }),
                        ["generationConfig"] = new JsonObject { ["temperature"] = 0.35, ["maxOutputTokens"] = 16384 }
                    };
                    if (attachSearch)
                        payload["tools"] = new JsonArray(new JsonObject { ["google_search"] = new JsonObject() });

                    try
                    {
                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); cts.CancelAfter(TimeSpan.FromSeconds(65));
                        var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{m}:streamGenerateContent?alt=sse")
                        { Content = new StringContent(ForModel(payload, m, minimal: false, richThinking: richThink).ToJsonString(), Encoding.UTF8, "application/json") };
                        req.Headers.Add("x-goog-api-key", key);
                        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                        if (!res.IsSuccessStatusCode)
                        {
                            var body = await res.Content.ReadAsStringAsync(cts.Token);
                            lastCode = (int)res.StatusCode; lastErr = ErrorOf(body); lastBody = body;
                            if (lastCode == 400 && attachSearch && pass == 0) continue; // retry same model without google_search
                            if (lastCode == 429 && !lastBody.Contains("prepayment", StringComparison.OrdinalIgnoreCase)) Cooldown[m] = DateTime.Now + RetryAfter(lastBody);
                            else if (lastCode == 404 || lastBody.Contains("prepayment", StringComparison.OrdinalIgnoreCase)) Cooldown[m] = DateTime.Now.AddHours(12);
                            else Cooldown[m] = DateTime.Now.AddSeconds(45);
                            // advance circular loop pointer to the next model
                            int mi = Array.IndexOf(UiFallbacks, m);
                            if (mi >= 0) _uiLoopIdx = (mi + 1) % UiFallbacks.Length;
                            break;
                        }

                        LastModel = m;
                        int okIdx = Array.IndexOf(UiFallbacks, m);
                        if (okIdx >= 0) _uiLoopIdx = (okIdx + 1) % UiFallbacks.Length; // rotate across the 5 models each call

                        var full = new StringBuilder();
                        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(cts.Token));
                        while (await reader.ReadLineAsync(cts.Token) is string line)
                        {
                            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
                            var json = line[6..].Trim();
                            if (json is "" or "[DONE]") continue;
                            try
                            {
                                var node = JsonNode.Parse(json);
                                var ps = node?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
                                if (ps == null) continue;
                                foreach (var pt in ps)
                                {
                                    if (pt?["thought"]?.GetValue<bool>() == true) continue;
                                    var txt = pt?["text"]?.GetValue<string>();
                                    if (!string.IsNullOrEmpty(txt))
                                    {
                                        full.Append(txt);
                                        onChunk(txt);
                                    }
                                }
                            }
                            catch { }
                        }
                        if (full.Length > 0) return full.ToString();
                        break;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; } catch (Exception ex) { lastCode = 503; lastErr = ex.Message; break; }
                }
            }
            if (round == 0) await Task.Delay(1500, cancellationToken);
        }
        throw new Exception(lastCode == 429
            ? "All 5 models in the loop (hydrogen → 3.8-flash → 3.5-flash → 3.5-flash-lite → 3.6-flash) hit quota right now. Wait ~60s and try again."
            : (lastErr != "" ? lastErr : $"UI generation failed ({lastCode})"));
    }

    // same as Generate(), but streams: onText gets each piece of the answer as it's written
    static async Task<JsonObject> GenerateStream(string key, string model, JsonObject payload, Action<string> onText, CancellationToken ct = default, bool richThinking = false)
    {
        var chain = new[] { model }.Concat(Fallbacks).Where(m => m != "").Distinct()
            .Where(m => !Cooldown.TryGetValue(m, out var until) || until < DateTime.Now).ToList();
        if (chain.Count == 0) chain = [Fallbacks[0]];
        int lastCode = 0; string lastErr = "", lastBody = "";
        foreach (var m in chain)
        {
            ct.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                HttpResponseMessage res;
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(richThinking ? 30 : 18));
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{m}:streamGenerateContent?alt=sse")
                    { Content = new StringContent(ForModel(payload, m, minimal: false, richThinking: richThinking).ToJsonString(), Encoding.UTF8, "application/json") };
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
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { lastCode = 503; lastErr = ex.Message; break; }
                LastModel = m;
                var parts = new JsonArray();
                using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
                while (await reader.ReadLineAsync(ct) is string line)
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

    // chat turn with live text: loops through tool calls like Ask(), streaming every round.
    // Supports single-hop inline tool screenshots (auto-prunes old tool screenshots) and instant CancellationToken abort.
    public static async Task<string> AskStream(string key, string model, string system, JsonArray history, JsonArray tools,
                                               Func<string, JsonObject, Task<string>> exec, Action<string> onText,
                                               Func<(byte[] jpg, string caption)?>? consumeImage = null,
                                               CancellationToken ct = default,
                                               bool richThinking = false)
    {
        for (int round = 0; round < 25; round++)
        {
            if (ct.IsCancellationRequested) return "Stopped.";
            var payload = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
                ["contents"] = history.DeepClone(),
                ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = tools.DeepClone() })
            };
            // Escalate reasoning depth automatically once the agent enters a multi-step tool loop
            bool deepTurn = richThinking || round >= 1;
            JsonObject content;
            try { content = await GenerateStream(key, model, payload, onText, ct, richThinking: deepTurn); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return "Stopped."; }
            if (ct.IsCancellationRequested) return "Stopped.";
            var parts = content["parts"]!.AsArray();
            if (parts.Count == 0) return "(no answer)";
            var calls = parts.Where(p => p?["functionCall"] != null).Select(p => p!["functionCall"]!).ToList();
            if (calls.Count == 0)
            {
                history.Add(content.DeepClone());
                return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
            }
            history.Add(content.DeepClone());
            var responses = new JsonArray();
            foreach (var c in calls)
            {
                if (ct.IsCancellationRequested)
                {
                    if (history.Count > 0) history.RemoveAt(history.Count - 1); // never leave an unpaired functionCall
                    return "Stopped.";
                }
                var name = c["name"]!.GetValue<string>();
                var result = CapResult(await exec(name, c["args"]?.AsObject() ?? []));
                responses.Add(new JsonObject { ["functionResponse"] = new JsonObject { ["name"] = name, ["response"] = new JsonObject { ["result"] = result } } });
            }
            if (ct.IsCancellationRequested)
            {
                if (history.Count > 0) history.RemoveAt(history.Count - 1);
                return "Stopped.";
            }
            var img = consumeImage?.Invoke();
            if (img is var (jpg, caption) && jpg.Length > 0)
            {
                PruneInlineImages(history);
                responses.Add(new JsonObject { ["text"] = caption });
                responses.Add(new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(jpg) } });
            }
            history.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }
        return "Done.";
    }

    static void PruneInlineImages(JsonArray history)
    {
        foreach (var turn in history)
        {
            if (turn?["parts"] is not JsonArray ps) continue;
            for (int i = 0; i < ps.Count; i++)
                if (ps[i]?["inlineData"] != null)
                    ps[i] = new JsonObject { ["text"] = "(earlier screenshot)" };
        }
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

        string[] preferredText = ["gemini-4-hydrogen", "gemini-3.8-flash", "gemini-3.5-flash", "gemini-3.5-flash-lite", "gemini-3.6-flash"];
        var availText = models.Where(m => m.methods.Contains("generateContent")).Select(m => m.name).ToHashSet();
        var text = preferredText.FirstOrDefault(availText.Contains) ?? "gemini-4-hydrogen";

        string[] preferredLive = ["gemini-4-live", "gemini-3.8-live", "gemini-3.8-live-extended-thinking", "gemini-4-live-translate", "gemini-3.5-live-translate-preview", "gemini-3.1-flash-live-preview", "gemini-2.5-flash-native-audio-latest"];
        var availLive = models.Where(m => m.methods.Contains("bidiGenerateContent")).Select(m => m.name).ToHashSet();
        var live = preferredLive.FirstOrDefault(availLive.Contains) ?? "";
        return (text, live);
    }

    // one user turn: loops through function calls until the model returns text
    public static async Task<string> Ask(string key, string model, string system, JsonArray history, JsonArray tools,
                                         Func<string, JsonObject, Task<string>> exec)
    {
        for (int round = 0; round < 25; round++)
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
                var result = CapResult(await exec(name, c["args"]?.AsObject() ?? []));
                responses.Add(new JsonObject { ["functionResponse"] = new JsonObject { ["name"] = name, ["response"] = new JsonObject { ["result"] = result } } });
            }
            history.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }
        return "Done.";
    }

    // Google Search grounding (uses high-quota 3.x Flash so it never burns Gemini 4 Hydrogen quota)
    public static async Task<string> Search(string key, string model, string query)
    {
        var searchModel = ModelChain(model, light: true)[0];
        var payload = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = query }) }),
            ["tools"] = new JsonArray(new JsonObject { ["google_search"] = new JsonObject() }),
            ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = 512 }
        };
        var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/models/{searchModel}:generateContent")
        { Content = new StringContent(ForModel(payload, searchModel, minimal: true).ToJsonString(), Encoding.UTF8, "application/json") };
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

    // one-shot image question (light=true uses 3.x Flash/Lite for background watch_until polling to preserve Gemini 4 quota)
    public static async Task<string> Vision(string key, string model, byte[] jpg, string question, bool light = false)
    {
        var payload = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(
                    new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(jpg) } },
                    new JsonObject { ["text"] = "This is the user's screen (normalized coordinate grid: 0,0 is top-left and 1000,1000 is bottom-right). A red ring marks their mouse pointer: words like this/here/that refer to what is under or next to it. If the question asks where to click, type, or interact, include the exact (x, y) center coordinates in 0..1000 range for each relevant button/input. " + question + " Answer briefly." })
            }),
            ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = light ? 160 : 512 }
        };
        var body = await Generate(key, model, payload, light: light, minimal: light);
        var parts = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [];
        return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
    }

    // Fast 2x micro-zoom pinpoint for small unnamed icons (0..100 local grid inside a 320px crop)
    public static async Task<(bool found, double gx, double gy)> PinpointInCrop(string key, string model, byte[] cropJpg, string target)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(target)) return (false, 50, 50);
        try
        {
            var payload = new JsonObject
            {
                ["contents"] = new JsonArray(new JsonObject
                {
                    ["role"] = "user",
                    ["parts"] = new JsonArray(
                        new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(cropJpg) } },
                        new JsonObject { ["text"] = $"This is a 2x zoomed square crop of the screen with faint dotted guide lines at 25, 50, and 75 on both axes (0,0 top-left to 100,100 bottom-right). Locate the exact center of the small icon/button \"{target}\". Reply ONLY with valid JSON: {{\"found\":true,\"x\":50,\"y\":50}} or {{\"found\":false,\"x\":50,\"y\":50}}." })
                }),
                ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = 60, ["responseMimeType"] = "application/json" }
            };
            var body = await Generate(key, model, payload, light: true, minimal: true);
            var parts = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [];
            var raw = string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
            var m = System.Text.RegularExpressions.Regex.Match(raw, @"\{[\s\S]*\}");
            if (!m.Success) return (false, 50, 50);
            var jo = JsonNode.Parse(m.Value)?.AsObject();
            bool found = jo?["found"]?.GetValue<bool>() == true;
            double gx = jo?["x"]?.GetValue<double>() ?? 50;
            double gy = jo?["y"]?.GetValue<double>() ?? 50;
            if (!found || gx < 2 || gx > 98 || gy < 2 || gy > 98) return (false, 50, 50);
            return (true, gx, gy);
        }
        catch { return (false, 50, 50); }
    }

    // one-shot text prompt (translate etc.; light=true uses 3.x Flash/Lite to preserve Gemini 4 quota)
    public static async Task<string> Quick(string key, string model, string prompt, bool light = false)
    {
        var payload = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt }) }),
            ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = 512 }
        };
        var body = await Generate(key, model, payload, light: light, minimal: true);
        var parts = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [];
        return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? "")).Trim();
    }

    // ---------- Gemini Decision 1 (POST /v1beta/decisions — 0 output tokens, calibrated probabilities) ----------
    const string DecisionModel = "gemini-decision-1";
    static DateTime _decisionCooldownUntil;
    public static bool DecisionAvailable => DateTime.Now >= _decisionCooldownUntil;

    public static JsonArray DecisionImageInput(byte[] jpg, string? note = null)
    {
        var arr = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(jpg),
                ["mime_type"] = "image/jpeg"
            }
        };
        if (!string.IsNullOrWhiteSpace(note))
            arr.Add(new JsonObject { ["type"] = "text", ["text"] = note });
        return arr;
    }

    static async Task<JsonObject?> CallDecision(string key, JsonNode input, JsonObject questions)
    {
        if (string.IsNullOrEmpty(key) || !DecisionAvailable) return null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var payload = new JsonObject
            {
                ["model"] = DecisionModel,
                ["input"] = input.DeepClone(),
                ["questions"] = questions
            };
            var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/decisions")
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("x-goog-api-key", key);
            var res = await Http.SendAsync(req, cts.Token);
            var body = await res.Content.ReadAsStringAsync(cts.Token);
            if (res.IsSuccessStatusCode)
                return JsonNode.Parse(body)?["answers"]?.AsObject();
            int code = (int)res.StatusCode;
            if (code == 429 && !body.Contains("prepayment", StringComparison.OrdinalIgnoreCase))
                _decisionCooldownUntil = DateTime.Now + RetryAfter(body);
            else if (code is 403 or 404 || body.Contains("prepayment", StringComparison.OrdinalIgnoreCase))
                _decisionCooldownUntil = DateTime.Now.AddHours(6);
            else
                _decisionCooldownUntil = DateTime.Now.AddMinutes(3);
        }
        catch { _decisionCooldownUntil = DateTime.Now.AddMinutes(2); }
        return null;
    }

    // calibrated yes/no ("noul") decision: returns (ok, P(yes), confidence)
    public static async Task<(bool ok, double prob, double confidence)> DecideYesNo(string key, JsonNode input, string instructions)
    {
        var qs = new JsonObject
        {
            ["q"] = new JsonObject { ["type"] = "noul", ["instructions"] = instructions }
        };
        var ans = (await CallDecision(key, input, qs))?["q"]?.AsObject();
        if (ans == null) return (false, 0, 0);
        double prob = ans["noul"]?.GetValue<double>() ?? 0;
        double conf = ans["confidence"]?.GetValue<double>() ?? 0;
        return (true, prob, conf);
    }

    // calibrated single-select ("choice") decision: returns (ok, chosenKey, confidence)
    public static async Task<(bool ok, string choice, double confidence)> DecideChoice(string key, JsonNode input, string instructions, Dictionary<string, string> criteria)
    {
        var crit = new JsonObject();
        foreach (var (k, v) in criteria) crit[k] = v;
        var qs = new JsonObject
        {
            ["q"] = new JsonObject { ["type"] = "choice", ["instructions"] = instructions, ["criteria"] = crit }
        };
        var ans = (await CallDecision(key, input, qs))?["q"]?.AsObject();
        if (ans == null) return (false, "", 0);
        string choice = ans["choice"]?.GetValue<string>() ?? "";
        double conf = ans["confidence"]?.GetValue<double>() ?? 0;
        return (choice != "", choice, conf);
    }

    // ---------- Antigravity Managed Agent (Interactions API v1beta: POST/GET /v1beta/interactions) ----------
    public const string AntigravityAgent = "antigravity-preview-09-2026";

    public sealed record InteractionResult(string Id, string Status, string? EnvironmentId, string OutputText, string? Error);

    public static async Task<InteractionResult> CreateAgentInteraction(
        string key,
        JsonNode input,
        string? agentModel = null,
        string? environmentId = null,
        string? previousInteractionId = null,
        bool background = true,
        CancellationToken ct = default)
    {
        var payload = new JsonObject
        {
            ["agent"] = AntigravityAgent,
            ["input"] = input.DeepClone(),
            ["environment"] = string.IsNullOrWhiteSpace(environmentId) ? "remote" : environmentId,
            ["store"] = true,
            ["background"] = background
        };
        if (!string.IsNullOrWhiteSpace(previousInteractionId))
            payload["previous_interaction_id"] = previousInteractionId;
        if (!string.IsNullOrWhiteSpace(agentModel))
        {
            payload["agent_config"] = new JsonObject
            {
                ["type"] = "antigravity",
                ["model"] = agentModel
            };
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/interactions")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-goog-api-key", key);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new Exception(ErrorOf(body));
        return ParseInteraction(body);
    }

    public static async Task<InteractionResult> GetInteraction(string key, string id, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/interactions/{Uri.EscapeDataString(id)}");
        req.Headers.Add("x-goog-api-key", key);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new Exception(ErrorOf(body));
        return ParseInteraction(body);
    }

    static InteractionResult ParseInteraction(string body)
    {
        var o = JsonNode.Parse(body)?.AsObject() ?? [];
        var id = o["id"]?.GetValue<string>() ?? "";
        var status = o["status"]?.GetValue<string>() ?? "unknown";
        var envId = o["environment_id"]?.GetValue<string>();
        var err = o["error"] is JsonObject eo ? (eo["message"]?.GetValue<string>() ?? eo.ToJsonString()) : o["error"]?.ToString();

        // Extract text from trailing model_output steps (modern Interactions v2/v3 steps schema)
        var sb = new StringBuilder();
        if (o["steps"] is JsonArray steps)
        {
            var trailing = new List<string>();
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                if (steps[i] is not JsonObject st) continue;
                var stType = st["type"]?.GetValue<string>() ?? "";
                if (stType == "model_output")
                {
                    var piece = ExtractContentText(st["content"]);
                    if (piece != "") trailing.Add(piece);
                }
                else if (trailing.Count > 0) break;
            }
            trailing.Reverse();
            sb.Append(string.Join("\n\n", trailing));
        }
        // Fallback if output_text or outputs is present
        if (sb.Length == 0 && o["output_text"]?.GetValue<string>() is string ot && ot != "")
            sb.Append(ot);
        if (sb.Length == 0 && o["outputs"] is JsonArray outs)
        {
            foreach (var item in outs)
                if (item?["text"]?.GetValue<string>() is string t && t != "")
                    sb.AppendLine(t);
        }

        return new InteractionResult(id, status, envId, sb.ToString().Trim(), err);
    }

    static string ExtractContentText(JsonNode? content)
    {
        if (content is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        if (content is not JsonArray arr) return "";
        var sb = new StringBuilder();
        foreach (var item in arr)
        {
            if (item is JsonObject co && co["type"]?.GetValue<string>() == "text" && co["text"]?.GetValue<string>() is string t)
                sb.Append(t);
        }
        return sb.ToString().Trim();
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
    NAudio.CoreAudioApi.WasapiCapture? _mic;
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
    public volatile bool AnsweringOnScreen;
    public bool Paused;  // session stays open, mic audio isn't sent
    long _muteUntil;     // ignore the mic briefly (our own start chime)
    public void MuteMic(int ms) => _muteUntil = Environment.TickCount64 + ms;
    public event Action? BargedIn;

    // ---- interruption-aware listening (laptop speakers + Bluetooth) ----
    // Keep sending clean 16 kHz silence while Gemini speaks so its server VAD stays primed for your very first word,
    // boost quiet laptop mics automatically, and keep 1 lead-in chunk so barge-in never clips your first syllable.
    static readonly string Silence100ms = Convert.ToBase64String(new byte[3200]);
    float _echoK = 0.55f;         // mic level per unit of playback level (per-session so noisy sessions never poison later ones)
    float _noise = 0.006f;        // background noise floor
    float _micGain = 1.6f;        // smooth continuous AGC (1.0x..3.2x) — never snaps mid-word
    readonly Queue<(long at, float lvl)> _outHist = new();
    readonly Queue<byte[]> _bargeChunks = new();
    byte[]? _leadChunk;
    Meter? _meter;

    // smooth gain + peak-safe soft limiter (no hard clipping, no sudden step drops on soft consonants)
    static string BoostBase64(ReadOnlySpan<byte> pcm, float g)
    {
        if (g <= 1.02f) return Convert.ToBase64String(pcm);
        // find peak so we never hard-clip loud syllables
        int peak = 1;
        for (int i = 0; i + 1 < pcm.Length; i += 2)
        {
            int a = Math.Abs((int)BitConverter.ToInt16(pcm.Slice(i, 2)));
            if (a > peak) peak = a;
        }
        float safeG = Math.Min(g, 29000f / peak);
        var buf = new byte[pcm.Length];
        for (int i = 0; i + 1 < pcm.Length; i += 2)
        {
            int v = (int)(BitConverter.ToInt16(pcm.Slice(i, 2)) * safeG);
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
        "gemini-4-live", "gemini-3.8-live", "gemini-3.8-live-extended-thinking",
        "gemini-4-live-translate", "gemini-3.5-live-translate-preview",
        "gemini-3.1-flash-live-preview", "gemini-2.5-flash-native-audio-latest"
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

        using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        NAudio.CoreAudioApi.MMDevice? micDev = null;
        try { micDev = en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.Role.Multimedia); } catch { }
        _mic = micDev != null ? new NAudio.CoreAudioApi.WasapiCapture(micDev) : new NAudio.CoreAudioApi.WasapiCapture();
        var fmt = _mic.WaveFormat;
        int srcRate = Math.Max(8000, fmt.SampleRate);
        int ch = Math.Max(1, fmt.Channels);
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
        int bytesPerSample = Math.Max(2, fmt.BitsPerSample / 8);
        int frameBytes = bytesPerSample * ch;
        double step = srcRate / 16000.0;
        var accum = new List<byte>(4096); // batch WASAPI ~10-20ms callbacks into clean 100ms (3200-byte) 16kHz PCM chunks
        _mic.DataAvailable += (_, e) =>
        {
            int frames = e.BytesRecorded / frameBytes;
            if (frames <= 0) return;
            int outSamples = Math.Max(1, (int)(frames / step));
            for (int i = 0; i < outSamples; i++)
            {
                // anti-aliased box-filter average across source frames in this 16kHz bin
                int f0 = (int)(i * step);
                int f1 = Math.Min(frames, Math.Max(f0 + 1, (int)((i + 1) * step)));
                float acc = 0;
                for (int f = f0; f < f1; f++)
                {
                    int off = f * frameBytes;
                    float s = 0;
                    for (int c = 0; c < ch; c++)
                    {
                        int p = off + c * bytesPerSample;
                        if (p + bytesPerSample > e.BytesRecorded) break;
                        s += isFloat
                            ? BitConverter.ToSingle(e.Buffer, p)
                            : BitConverter.ToInt16(e.Buffer, p) / 32768f;
                    }
                    acc += s / ch;
                }
                short pcm = (short)Math.Clamp((int)(acc / (f1 - f0) * 32767f), short.MinValue, short.MaxValue);
                accum.Add((byte)pcm); accum.Add((byte)(pcm >> 8));
            }
            while (accum.Count >= 3200)
            {
                var chunk = accum.GetRange(0, 3200).ToArray();
                accum.RemoveRange(0, 3200);
                OnMicChunk(chunk);
            }
        };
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
                    // responsive turn detection: hear soft speech clearly and finish turns promptly without hanging silent
                    ["realtimeInputConfig"] = new JsonObject
                    {
                        ["automaticActivityDetection"] = new JsonObject
                        {
                            ["startOfSpeechSensitivity"] = "START_SENSITIVITY_HIGH",
                            ["endOfSpeechSensitivity"] = "END_SENSITIVITY_HIGH",
                            ["prefixPaddingMs"] = 200,
                            ["silenceDurationMs"] = 500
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

    void OnMicChunk(byte[] pcm)
    {
        // RMS level for the orb animation + smooth continuous AGC
        double sum = 0; int n = pcm.Length / 2;
        for (int i = 0; i < pcm.Length; i += 2) { short v = BitConverter.ToInt16(pcm, i); sum += v * v; }
        double rms = Math.Sqrt(sum / Math.Max(1, n));
        var level = (float)Math.Min(1, rms / 6000);
        Level?.Invoke(level);
        if (Paused) return;
        if (AnsweringOnScreen || Environment.TickCount64 < _muteUntil)
        {
            _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Silence100ms, ["mimeType"] = "audio/pcm;rate=16000" } } });
            return;
        }

        if (Speaking)
        {
            float outPeak = RecentOutPeak();
            float echo = _echoK * outPeak;
            float bar = Math.Max(_noise * 2.8f + 0.020f, echo * 1.75f + 0.025f);
            if (level <= bar)
            {
                // only learn echo when sound looks like speaker bleed (not a brief word from you)
                if (outPeak > 0.03f && level > _noise * 1.5f && level < echo * 1.6f + 0.04f)
                {
                    float r = Math.Clamp(level / outPeak, 0.08f, 1.4f);
                    _echoK += (r - _echoK) * (r > _echoK ? 0.08f : 0.02f);
                }
                _loud = Math.Max(0, _loud - 1);
                if (_loud == 0)
                {
                    _bargeChunks.Clear();
                    _leadChunk = pcm;
                    if (_meter != null) _meter.Gain = 1;
                }
                // keep Gemini's server VAD fed with clean silence so your next turn starts instantaneously
                _ = Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Silence100ms, ["mimeType"] = "audio/pcm;rate=16000" } } });
                return;
            }
            if (_loud == 0 && _leadChunk != null) { _bargeChunks.Enqueue(_leadChunk); _leadChunk = null; }
            _loud++;
            _bargeChunks.Enqueue(pcm);
            while (_bargeChunks.Count > 4) _bargeChunks.Dequeue();
            if (_meter != null) _meter.Gain = 0.25f; // first sign of you: Gemini gets quieter right away
            if (_loud < 2)                           // ~200 ms clearly louder than the speaker = real barge-in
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
        // smooth continuous AGC: gently tracks speech loudness without snapping gain down mid-word
        bool speech = rms > Math.Max(65, _noise * 6000 * 1.8);
        if (speech) _micGain = (float)(_micGain * 0.88 + Math.Clamp(2600 / rms, 1.0, 3.2) * 0.12);
        var b64 = BoostBase64(pcm, _micGain);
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
                    if (!Paused && sc["inputTranscription"]?["text"]?.GetValue<string>() is string ut) UserText?.Invoke(ut);
                    if (!Paused && !_drop && sc["outputTranscription"]?["text"]?.GetValue<string>() is string mt) ModelText?.Invoke(mt);
                    foreach (var p in sc["modelTurn"]?["parts"]?.AsArray() ?? [])
                        if (!Paused && !_drop && p?["inlineData"]?["data"]?.GetValue<string>() is string audio)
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
