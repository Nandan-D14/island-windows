using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Island;

public partial class MainWindow
{
    OpenUiStageWindow? _soloWindow;
    readonly List<OpenUiStageWindow> _temporarilyHidden = [];

    void RestoreSolo()
    {
        var owner = _soloWindow;
        _soloWindow = null;
        owner?.SendBusEvent("window_focus", new JsonObject { ["active"] = false });
        foreach (var window in _temporarilyHidden.Where(_openUiWidgets.Contains).ToArray())
            window.RevealWidget(_desktopVisible);
        _temporarilyHidden.Clear();
        if (owner?.IsVisible == true) owner.Activate();
    }

    void ToggleSolo(OpenUiStageWindow owner)
    {
        bool restore = owner == _soloWindow;
        RestoreSolo();
        if (restore) return;
        _temporarilyHidden.AddRange(_openUiWidgets.Where(w => w != owner && w.IsVisible));
        if (_temporarilyHidden.Count == 0) { owner.SendToast("Only this widget is open"); return; }
        _soloWindow = owner;
        foreach (var w in _temporarilyHidden) w.HideWidget();
        owner.SendBusEvent("window_focus",new JsonObject { ["active"] = true });
        owner.Activate();
    }

    static (string title,string code,double width)? DeskWidget(string text)
    {
        const string root = "root = Stack([w], \"column\", \"none\")\nw = ";
        var topic = System.Text.RegularExpressions.Regex.Replace(text.Trim().TrimEnd('?','!','.').Replace('’', '\'').ToLowerInvariant(),
            @"^(?:/demo |(?:show|open|create|give)(?: me)? (?:a |the )?)", "");
        if (topic.EndsWith(" widget")) topic = topic[..^7];
        if (topic is "forces" or "force lab" or "newton's second law" or "newton's laws")
            return ("Newton’s second law", root + "LiquidForcesWidget(10, 80, 30, 0.4)", 388);
        if (topic is "world news" or "news" or "trending news" or "today's trending news" or "headlines" or "today's news" or "world headlines")
            return ("World headlines",root + "LiquidBriefWidget(\"news\")",360);
        var forecast = System.Text.RegularExpressions.Regex.Match(topic, @"^(?:local )?(?:weather|forecast)(?: (?:in|for) ([\p{L} .'-]{2,60}))?$");
        if (forecast.Success)
            return ("Weather",root + $"LiquidBriefWidget(\"weather\", {JsonSerializer.Serialize(forecast.Groups[1].Value)})",324);
        if (topic is "calculator" or "calc")
            return ("Calculator",root + "LiquidCalcWidget(\"Calculator\")",298);
        return null;
    }

    async void OnDeskTool(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tool }) return;
        if (tool == "screen") StartScreenToWidget();
        else await TryDeskCommand(tool);
    }

    async Task<bool> TryDeskCommand(string text, bool? pin = null)
    {
        if (DeskWidget(text) is not { } item) return false;
        try
        {
            var existing = _openUiWidgets.FirstOrDefault(w => w.CurrentCode == item.code && !w.IsGenerating);
            if (existing != null)
            {
                if (pin.HasValue && existing.IsPinned != pin.Value) ChangeWidgetPin(existing, pin.Value);
                existing.RevealWidget(_desktopVisible);
                if (!existing.IsVisible) { ShowToast("Saved on desktop · Win+D to view", System.Windows.Media.Colors.White); return true; }
                existing.SendToast("Already open");
                return true;
            }
            var window = await CreateOrGetWidgetAsync(item.width, 320, false, desktopPin: pin == true);
            window.SendRender(item.title, item.code, false, "Island");
            if (pin == true) ChangeWidgetPin(window, true);
        }
        catch (Exception ex) { AppendChat("Island", "Could not open widget. " + ex.Message, true); }
        return true;
    }

    async Task LoadBrief(OpenUiStageWindow window, string feed, string city, string request)
    {
        if (request.Length > 64 || city.Length > 100 || feed is not ("weather" or "news")) return;
        var response = new JsonObject { ["request"] = request, ["kind"] = "brief" };
        try
        {
            if (feed == "weather")
            {
                if (city.Length != 0 && !System.Text.RegularExpressions.Regex.IsMatch(city, @"^[\p{L} .'-]{2,60}$"))
                    throw new ArgumentException("Invalid city");
                var (lat, lon, name) = city.Length == 0 ? await Locate() : await FindCity(city);
                var url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=5");
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
                var now = doc.RootElement.GetProperty("current");
                var daily = doc.RootElement.GetProperty("daily");
                bool night = now.GetProperty("is_day").GetInt32() == 0;
                int code = now.GetProperty("weather_code").GetInt32();
                response["weather"] = JsonSerializer.SerializeToNode(new
                {
                    city = name, night, description = Wmo(code, !night).desc,
                    degrees = Math.Round(now.GetProperty("temperature_2m").GetDouble()),
                    days = Enumerable.Range(0,5).Select(i => new
                    {
                        label = i == 0 ? "Today" : DateOnly.Parse(daily.GetProperty("time")[i].GetString()!).ToString("ddd"),
                        low = Math.Round(daily.GetProperty("temperature_2m_min")[i].GetDouble()),
                        high = Math.Round(daily.GetProperty("temperature_2m_max")[i].GetDouble()),
                        rain = daily.GetProperty("precipitation_probability_max")[i].GetInt32(),
                        code = i == 0 ? code : daily.GetProperty("weather_code")[i].GetInt32()
                    })
                });
            }
            else
            {
                var rss = XDocument.Parse(await Http.GetStringAsync("https://feeds.bbci.co.uk/news/world/rss.xml"));
                var stories = new JsonArray();
                foreach (var item in rss.Descendants("item"))
                {
                    var headline = item.Element("title")?.Value.Trim();
                    if (string.IsNullOrEmpty(headline) || !Uri.TryCreate(item.Element("link")?.Value, UriKind.Absolute, out var url)
                        || url.Scheme != "https" || url.Host is not ("www.bbc.com" or "www.bbc.co.uk")) continue;
                    var published = DateTimeOffset.TryParse(item.Element("pubDate")?.Value,out var time)
                        ? time.ToLocalTime().ToString("MMM d · HH:mm") : "";
                    stories.Add(new JsonObject { ["headline"] = headline, ["url"] = url.AbsoluteUri, ["published"] = published });
                    if (stories.Count == 12) break;
                }
                if (stories.Count == 0) throw new InvalidOperationException();
                response["stories"] = stories;
            }
        }
        catch
        {
            response["error"] = feed == "weather" ? "Forecast unavailable. Check the city and retry." : "Couldn’t load headlines. Try refreshing.";
        }
        window.SendBusEvent("brief", response);
    }

    static async Task<(double, double, string)> FindCity(string city)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=en";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        var result = doc.RootElement.GetProperty("results")[0];
        return (result.GetProperty("latitude").GetDouble(), result.GetProperty("longitude").GetDouble(),
            result.GetProperty("name").GetString() ?? city);
    }
}
