using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;

namespace Island;

public partial class MainWindow
{
    QuickQuestion? _question;
    bool _voiceQuestion;

    static JsonObject InputTool()
    {
        var tool = OptTool("ask_input",
            "Show a small on-screen question and wait for a typed or clicked answer. Use for missing preferences or details only. Never request secrets or use this for permissions.",
            ["question"], ("question", "string", "One short question"),
            ("options", "array", "Up to six concise choices. Omit for a typed answer."),
            ("multiple", "boolean", "True to allow selecting more than one option"));
        tool["parameters"]!["properties"]!["options"]!["items"] = new JsonObject { ["type"] = "string" };
        return tool;
    }

    async Task<QuickAnswer?> ShowQuestion(QuickQuestion panel, bool voice = false)
    {
        if (_locked || _question != null) return null;
        _question = panel;
        _voiceQuestion = voice;
        var session = _live;
        if (session != null) session.AnsweringOnScreen = true;
        try
        {
            panel.Owner = this;
            panel.Show();
            panel.Activate();
            return await panel.Result;
        }
        finally
        {
            _question = null;
            _voiceQuestion = false;
            if (session != null)
            {
                session.LastActivity = DateTime.Now;
                session.AnsweringOnScreen = false;
            }
        }
    }

    async Task<string> AskForInput(JsonObject args, bool voice)
    {
        var question = args["question"]?.ToString().Trim() ?? "";
        if (question.Length is 0 or > 200) return "Ask one short question (up to 200 characters).";
        var options = (args["options"] as JsonArray ?? new JsonArray())
            .Select(v => v?.ToString().Trim() ?? "").Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(7).ToArray();
        if (options.Length > 6 || options.Any(s => s.Length > 80)) return "Use at most six short choices (up to 80 characters each).";
        var result = await ShowQuestion(new QuickQuestion(question, options,
            bool.TryParse(args["multiple"]?.ToString(), out var many) && many), voice);
        if (result == null || _locked || !_ai.AiEnabled)
            return "Cancelled. Stop this task without taking action or asking again.";
        return JsonSerializer.Serialize(new { choices = result.Choices, text = result.Text });
    }

    async void OnSetupWidgets(object sender, RoutedEventArgs e) => await SetupWidgets();

    async Task SetupWidgets()
    {
        if (_question != null) { _question.Activate(); return; }
        try
        {
            var tools = await ShowQuestion(new QuickQuestion("What do you want on your desk?",
                ["Forecast", "Headlines", "Calculator", "Force lab"], multiple: true, local: true,
                hint: "Choose one or more widgets.", badge: "Choose widgets"));
            if (tools == null) return;
            string city = "";
            if (tools.Choices.Contains("Forecast"))
            {
                var hint = "Enter a city name for Open-Meteo.";
                while (true)
                {
                    var place = await ShowQuestion(new QuickQuestion("Where should I check the weather?",
                        [], local: true, hint: hint, badge: "Forecast"));
                    if (place == null) return;
                    city = place.Text;
                    if (Regex.IsMatch(city, @"^[\p{L}][\p{L} .'-]{1,59}$")) break;
                    hint = "Use a city name, like Bengaluru or New York.";
                }
            }
            var mode = await ShowQuestion(new QuickQuestion("Where should they appear?",
                ["Desktop only", "Float above apps"], local: true, badge: "Placement",
                hint: "Desktop widgets hide while you use apps and return when Island starts.", action: "Apply"));
            if (mode == null) return;
            foreach (var name in tools.Choices)
                await TryDeskCommand(name == "Forecast" ? "weather in " + city : name, mode.Choices[0] == "Desktop only");
        }
        catch (Exception ex) { AppendChat("Island", "Could not set up widgets. " + ex.Message, true); }
    }
}
