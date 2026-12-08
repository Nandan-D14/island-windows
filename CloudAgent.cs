using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace Island;

// Dynamic Antigravity Managed Agent (antigravity-preview-09-2026) integration:
//  - Runs autonomous multi-step coding, Python/Node/Bash computation, file/CSV analysis, and deep web research
//    inside a Google-hosted remote Linux sandbox via the Interactions API (v1beta).
//  - Dynamically selects model tier (hydrogen / argon / neon / carbon), injects local files or screen/canvas
//    screenshots, reuses the remote sandbox environment across follow-up turns, and runs either synchronously
//    or in the background with live Island pill status + completion notification.
public partial class MainWindow
{
    CancellationTokenSource? _cloudCts;
    string _cloudGoal = "";
    string _cloudStatus = "";
    string _cloudLastResult = "";
    string? _cloudEnvId;
    string? _cloudPrevId;
    DateTime _cloudLastAt;

    static readonly string[] BlockedFileTokens = [".env", ".pem", ".key", "id_rsa", "id_ed25519", "ai.json", "credentials", "secret"];

    static IEnumerable<JsonObject> CloudAgentTools() =>
    [
        OptTool("run_cloud_agent",
            "Delegate complex multi-step work to Google's Antigravity Managed Agent (antigravity-preview-09-2026) running in a secure remote Linux sandbox with Bash, Python, Node.js, file workspace, and web search/fetch. Use dynamically for exact math/finance/data analysis, CSV/JSON/PDF processing, writing and testing code before returning it, or deep multi-page research. Do NOT use for quick chat or local Windows/phone/canvas actions.",
            ["task"],
            ("task", "string", "Clear, complete description of the task for the Antigravity agent to execute and verify."),
            ("goal", "string", "Short 2-5 word label shown on the Island pill while running, e.g. 'Analyzing sales.csv' or 'Comparing laptops'."),
            ("model_tier", "string", "Optional model tier: auto (default), fast (gemini-4-hydrogen), balanced (gemini-4-argon), deep (gemini-4-neon), or max (gemini-4-carbon)."),
            ("include_screen", "boolean", "If true, attaches a screenshot of the user's screen (including any Screen Canvas drawings) as visual context."),
            ("file_path", "string", "Optional local file path or filename in Downloads/Desktop/Documents (CSV, JSON, code, text, PDF, or image) to send into the cloud sandbox."),
            ("continue_session", "boolean", "If true (default), reuses the active remote sandbox workspace from recent turns so files and state persist. Set false for a fresh sandbox."),
            ("background", "boolean", "If true (default for heavy/research tasks), runs asynchronously with live pill status and notifies the user on completion. If false, waits up to 90s and returns the verified result directly in this turn.")),
        OptTool("cloud_agent_status",
            "Check whether the Antigravity cloud agent is currently running, or retrieve its latest completed result.",
            []),
        OptTool("stop_cloud_agent",
            "Cancel an active background Antigravity cloud agent task and optionally reset the remote sandbox workspace.",
            [],
            ("reset_sandbox", "boolean", "If true, also clears the saved remote sandbox environment so the next run starts fresh."))
    ];

    static string PickAntigravityModel(string tier, string task, bool hasFile)
    {
        var t = tier.Trim().ToLowerInvariant();
        if (t is "fast" or "hydrogen") return "gemini-4-hydrogen";
        if (t is "balanced" or "argon") return "gemini-4-argon";
        if (t is "deep" or "neon") return "gemini-4-neon";
        if (t is "max" or "carbon") return "gemini-4-carbon";

        // Dynamic "auto" selection based on task complexity
        var q = task.ToLowerInvariant();
        if (q.Contains("security audit") || q.Contains("formal proof") || q.Contains("vulnerability") || q.Contains("architecture review"))
            return "gemini-4-carbon";
        if (q.Contains("deep research") || q.Contains("compare") || q.Contains("comprehensive") || q.Contains("benchmark") || q.Contains("in-depth"))
            return "gemini-4-neon";
        if (hasFile || q.Contains("python") || q.Contains("script") || q.Contains("code") || q.Contains("csv") || q.Contains("json") || q.Contains("debug") || q.Contains("test"))
            return "gemini-4-argon";
        return "gemini-4-hydrogen";
    }

    async Task<string?> ExecCloudAgent(string name, JsonObject a)
    {
        string S(string k) => a[k]?.ToString() ?? "";
        bool B(string k, bool def) => a[k] != null && bool.TryParse(a[k]!.ToString(), out var b) ? b : def;

        switch (name)
        {
            case "run_cloud_agent":
            {
                if (_ai.Key == "") return "Needs a Gemini API key first.";
                var task = S("task").Trim();
                if (task == "") return "No task provided.";

                var goal = S("goal").Trim();
                if (goal == "") goal = Trim(task, 26);

                var filePath = S("file_path").Trim();
                var tier = S("model_tier").Trim();
                bool includeScreen = B("include_screen", false);
                bool continueSession = B("continue_session", true);
                bool background = B("background", true);

                // Expire stale sandbox handles after 25 minutes
                if (!continueSession || (DateTime.Now - _cloudLastAt).TotalMinutes > 25)
                {
                    _cloudEnvId = null;
                    _cloudPrevId = null;
                }

                var (inputNode, fileNote, err) = await BuildCloudInputAsync(task, includeScreen, filePath);
                if (err != null) return err;

                var model = PickAntigravityModel(tier, task, filePath != "");
                StopCloudAgent(silent: true, resetSandbox: false);

                var cts = _cloudCts = new CancellationTokenSource();
                _cloudGoal = goal;
                _cloudStatus = $"starting ({model})…";
                SetWatchLine($"\u2726 {Trim(goal, 26)}");

                if (background)
                {
                    ShowToast($"\u2726 Cloud agent started · {Trim(goal, 30)}", Color.FromRgb(0x32, 0xAD, 0xE6));
                    _ = Task.Run(() => RunCloudBackgroundAsync(cts.Token, goal, model, inputNode, fileNote));
                    return $"Started Antigravity cloud agent ({model}) in the background for “{goal}”{fileNote}. I'll notify you and post the verified result in chat when it finishes.";
                }

                // Synchronous mode: wait up to 90s and return result directly in this tool call
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(90));
                    var res = await ExecuteCloudInteractionAsync(model, inputNode, background: true, timeout.Token);
                    await Dispatcher.InvokeAsync(() => { _cloudCts = null; _cloudGoal = ""; SetWatchLine(null); });
                    if (res.Status == "completed")
                    {
                        _cloudLastResult = res.OutputText;
                        _cloudStatus = "completed";
                        return string.IsNullOrWhiteSpace(res.OutputText) ? "Cloud agent completed with no text output." : res.OutputText;
                    }
                    return $"Cloud agent ended with status '{res.Status}': {res.Error ?? "unknown error"}";
                }
                catch (OperationCanceledException)
                {
                    await Dispatcher.InvokeAsync(() => { _cloudCts = null; _cloudGoal = ""; SetWatchLine(null); });
                    return "Cloud agent timed out or was cancelled. You can re-run with background=true for longer tasks.";
                }
                catch (Exception ex)
                {
                    await Dispatcher.InvokeAsync(() => { _cloudCts = null; _cloudGoal = ""; SetWatchLine(null); });
                    return "Cloud agent error: " + ex.Message;
                }
            }

            case "cloud_agent_status":
            {
                if (_cloudCts != null)
                    return $"Antigravity cloud agent is running “{_cloudGoal}” · {_cloudStatus}";
                if (_cloudLastResult != "")
                    return $"Last cloud agent result ({_cloudStatus}):\n{_cloudLastResult}";
                return "No cloud agent task has run yet.";
            }

            case "stop_cloud_agent":
            {
                bool reset = B("reset_sandbox", false);
                return StopCloudAgent(silent: false, resetSandbox: reset);
            }
        }
        return null;
    }

    string StopCloudAgent(bool silent, bool resetSandbox)
    {
        bool wasRunning = _cloudCts != null;
        if (_cloudCts != null)
        {
            _cloudCts.Cancel();
            _cloudCts = null;
        }
        var old = _cloudGoal;
        _cloudGoal = "";
        if (resetSandbox) { _cloudEnvId = null; _cloudPrevId = null; }
        Dispatcher.InvokeAsync(() =>
        {
            if (wasRunning) SetWatchLine(null);
            if (!silent && wasRunning) ShowToast("Cloud agent stopped", Colors.White);
        });
        if (wasRunning) return $"Stopped cloud agent “{old}”" + (resetSandbox ? " and reset sandbox." : ".");
        return resetSandbox ? "Cloud sandbox reset." : "No cloud agent task is currently running.";
    }

    async Task<(JsonNode input, string fileNote, string? error)> BuildCloudInputAsync(string task, bool includeScreen, string filePath)
    {
        var blocks = new JsonArray();
        string fileNote = "";

        if (includeScreen)
        {
            var jpg = await Task.Run(() => ScreenGrab.Jpeg(1600, 70));
            blocks.Add(new JsonObject
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(jpg),
                ["mime_type"] = "image/jpeg"
            });
            blocks.Add(new JsonObject
            {
                ["type"] = "text",
                ["text"] = CanvasHasUserInk
                    ? "(Attached: screenshot of the user's screen including their hand-drawn Screen Canvas annotations.)"
                    : "(Attached: current screenshot of the user's screen.)"
            });
        }

        if (filePath != "")
        {
            var resolved = ResolveLocalFile(filePath);
            if (resolved == null)
                return (JsonValue.Create(task)!, "", $"Couldn't find local file “{filePath}”.");

            var lower = resolved.ToLowerInvariant();
            if (BlockedFileTokens.Any(tok => lower.Contains(tok)))
                return (JsonValue.Create(task)!, "", "Blocked: won't upload sensitive key/credential/.env files to the cloud sandbox.");

            var info = new FileInfo(resolved);
            var ext = info.Extension.ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".pdf")
            {
                if (info.Length > 4 * 1024 * 1024)
                    return (JsonValue.Create(task)!, "", $"File “{info.Name}” is over the 4 MB inline upload limit.");
                var bytes = await File.ReadAllBytesAsync(resolved);
                string mime = ext switch
                {
                    ".png" => "image/png",
                    ".webp" => "image/webp",
                    ".pdf" => "application/pdf",
                    _ => "image/jpeg"
                };
                blocks.Add(new JsonObject
                {
                    ["type"] = ext == ".pdf" ? "document" : "image",
                    ["data"] = Convert.ToBase64String(bytes),
                    ["mime_type"] = mime
                });
                fileNote = $" with {info.Name}";
            }
            else
            {
                if (info.Length > 150 * 1024)
                    return (JsonValue.Create(task)!, "", $"Text file “{info.Name}” is larger than 150 KB.");
                var txt = await File.ReadAllTextAsync(resolved);
                blocks.Add(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = $"--- Attached file: {info.Name} ---\n{txt}\n--- End of {info.Name} ---"
                });
                fileNote = $" with {info.Name}";
            }
        }

        blocks.Add(new JsonObject { ["type"] = "text", ["text"] = task });
        return (blocks.Count == 1 ? JsonValue.Create(task)! : blocks, fileNote, null);
    }

    static string? ResolveLocalFile(string pathOrName)
    {
        if (File.Exists(pathOrName)) return Path.GetFullPath(pathOrName);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new[]
        {
            Path.Combine(home, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        foreach (var d in dirs.Where(Directory.Exists))
        {
            var exact = Path.Combine(d, pathOrName);
            if (File.Exists(exact)) return exact;
            var fuzzy = Directory.EnumerateFiles(d)
                .Where(f => Path.GetFileName(f).Contains(pathOrName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (fuzzy != null) return fuzzy;
        }
        return null;
    }

    async Task<Gemini.InteractionResult> ExecuteCloudInteractionAsync(string model, JsonNode inputNode, bool background, CancellationToken ct)
    {
        var cur = await Gemini.CreateAgentInteraction(
            _ai.Key,
            inputNode,
            agentModel: model,
            environmentId: _cloudEnvId,
            previousInteractionId: _cloudPrevId,
            background: background,
            ct: ct);

        if (!string.IsNullOrWhiteSpace(cur.EnvironmentId)) _cloudEnvId = cur.EnvironmentId;
        if (!string.IsNullOrWhiteSpace(cur.Id)) _cloudPrevId = cur.Id;
        _cloudLastAt = DateTime.Now;

        int polls = 0;
        while (cur.Status is "in_progress" or "queued" && !ct.IsCancellationRequested)
        {
            polls++;
            _cloudStatus = $"working ({polls * 4}s)…";
            await Task.Delay(4000, ct);
            cur = await Gemini.GetInteraction(_ai.Key, cur.Id, ct);
            if (!string.IsNullOrWhiteSpace(cur.EnvironmentId)) _cloudEnvId = cur.EnvironmentId;
            _cloudLastAt = DateTime.Now;
        }
        return cur;
    }

    async Task RunCloudBackgroundAsync(CancellationToken ct, string goal, string model, JsonNode inputNode, string fileNote)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            var res = await ExecuteCloudInteractionAsync(model, inputNode, background: true, timeout.Token);

            await Dispatcher.InvokeAsync(() =>
            {
                _cloudCts = null;
                _cloudGoal = "";
                SetWatchLine(null);

                if (res.Status == "completed")
                {
                    var text = string.IsNullOrWhiteSpace(res.OutputText) ? "(Completed with no text output.)" : res.OutputText;
                    _cloudLastResult = text;
                    _cloudStatus = "completed";

                    var run = AppendChat("Gemini", $"**Antigravity ({goal}{fileNote})**\n\n{text}");
                    RenderReply(run);
                    LogAction($"Cloud agent: {goal}", Short(text));
                    ShowNotification("Cloud agent finished", goal, Short(text.Replace('\n', ' ')), "\u2726", urgent: true);

                    if (_live != null && !_live.Paused)
                        _ = _live.SendText($"[System note: the background Antigravity cloud agent task '{goal}' just finished. Summary: {Short(text, 320)}. Tell the user briefly!]");
                }
                else
                {
                    var err = res.Error ?? res.Status;
                    _cloudStatus = "failed: " + err;
                    AppendChat("Gemini", $"Cloud agent ({goal}) stopped: {err}", dim: true);
                    LogAction($"Cloud agent failed: {goal}", Short(err));
                    ShowNotification("Cloud agent failed", goal, Short(err), "\uE783", urgent: true);
                }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _cloudCts = null;
                _cloudGoal = "";
                SetWatchLine(null);
                _cloudStatus = "error: " + ex.Message;
                AppendChat("Gemini", $"Cloud agent ({goal}) error: {ex.Message}", dim: true);
                LogAction($"Cloud agent error: {goal}", Short(ex.Message));
                ShowNotification("Cloud agent error", goal, Short(ex.Message), "\uE783", urgent: true);
            });
        }
    }

    static string Short(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
