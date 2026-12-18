using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;

namespace Island;
static class ScreenGrab
{
    public static string RegionDataUrl(int x, int y, int w, int h, int quality) => "";
}

// Use a test host for the production command parser and widget events.
public partial class MainWindow
{
    static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    readonly List<OpenUiStageWindow> _openUiWidgets = [];
    bool _desktopVisible = true;
    void SaveOpenUiToNotes(string title,string code) => throw new NotSupportedException();
    void CloseWidget(OpenUiStageWindow window) => window.Close();
    void ShowToast(string text, System.Windows.Media.Color color) {}
    static Task<(double,double,string)> Locate() => throw new NotSupportedException();
    void StartScreenToWidget() => throw new NotSupportedException();
    void AppendChat(string from,string text,bool error) => throw new Exception(text);
    async Task<OpenUiStageWindow> CreateOrGetWidgetAsync(double w,double h,bool replace,bool desktopPin = false)
    {
        if (replace || !desktopPin) throw new NotSupportedException();
        var window = new OpenUiStageWindow(w, h);
        window.SetPinned(true);
        Attach(window);
        await window.PrepareWidgetAsync(_desktopVisible);
        return window;
    }
    internal async Task<OpenUiStageWindow> RestoreHidden(string id)
    {
        _desktopVisible = false;
        await RestorePinnedWidgetsAsync();
        var window = _openUiWidgets.Single(w => w.LibraryId == id);
        window.Left = window.Top = -5000;
        return window;
    }
    internal void Attach(OpenUiStageWindow win)
    {
        _openUiWidgets.Add(win);
        ConnectLibrary(win);
        win.SoloRequested += ToggleSolo;
        win.BriefRequested += (w,feed,city,id) => _ = LoadBrief(w,feed,city,id);
    }
    internal static void Open(OpenUiStageWindow win, string text)
    {
        var item = DeskWidget(text) ?? throw new Exception("Unrecognized command " + text);
        win.SendRender(item.title,item.code,false);
    }
}

static class Smoke
{
    public static readonly string Profile = Path.Combine(AppContext.BaseDirectory, "test-data");
    static readonly Stopwatch Elapsed = Stopwatch.StartNew();

    [STAThread]
    static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                await Run();
                app.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        };
        return app.Run();
    }

    static async Task Until(Func<Task<bool>> predicate, string operation)
    {
        var start = Elapsed.Elapsed;
        while (!await predicate())
        {
            if ((Elapsed.Elapsed - start).TotalSeconds > 16) throw new TimeoutException(operation);
            await Task.Delay(75);
        }
    }

    static async Task CheckQuestions()
    {
        static void Capture(QuickQuestion question, string name)
        {
            if (Environment.GetEnvironmentVariable("ISLAND_SMOKE_OUTPUT") is not { } output) return;
            question.UpdateLayout();
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(question.ActualWidth * 2),
                (int)Math.Ceiling(question.ActualHeight * 2),192,192,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(question);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(output, name + ".png"));
            encoder.Save(file);
        }
        static QuickQuestion Show(string title, string[] options, bool many = false)
        {
            var q = new QuickQuestion(title,options,many) { Left = -4000, ShowActivated = false, Topmost = false };
            q.Show();
            if (q.Submit.IsEnabled) throw new Exception("Empty answer allowed");
            return q;
        }
        static void Send(QuickQuestion q) => q.Submit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var multi = Show("Which files should I include?",["Photos","Documents","Videos"],true);
        ((System.Windows.Controls.CheckBox)multi.Options.Children[0]).IsChecked = true;
        ((System.Windows.Controls.CheckBox)multi.Options.Children[2]).IsChecked = true;
        multi.Answer.Text = "Also include PDFs";
        Capture(multi,"question");
        Send(multi);
        var result = await multi.Result;
        if (result?.Text != "Also include PDFs" || !result.Choices.SequenceEqual(["Photos","Videos"])) throw new Exception("Multi answer");
        var single = Show("Which format do you prefer?",["JPEG","PNG","WebP"]);
        var first = (System.Windows.Controls.RadioButton)single.Options.Children[0];
        first.IsChecked = true;
        single.Answer.Text = "AVIF";
        if (first.IsChecked == true) throw new Exception("Choice not cleared");
        ((System.Windows.Controls.RadioButton)single.Options.Children[1]).IsChecked = true;
        Capture(single,"question-single");
        Send(single);
        result = await single.Result;
        if (result?.Choices.Single() != "PNG" || result.Text != "") throw new Exception("Single answer");
        var text = Show("Where are you travelling?",[]);
        text.Answer.Text = "  Bengaluru  ";
        Capture(text,"question-text");
        Send(text);
        if ((await text.Result)?.Text != "Bengaluru") throw new Exception("Text input");
        var cancel = Show("What is your project called?",[]);
        cancel.Answer.Text = "unsent";
        cancel.Close();
        if (await cancel.Result is not null) throw new Exception("Cancelled answer leaked");
        Console.WriteLine("PASS typed, single, multiple, custom, cancel");
    }

    static async Task Run()
    {
        await CheckQuestions();
        const string code = """
            root = Stack([w], "column", "none")
            w = LiquidChecklistWidget("Plan", [{text: "Native test", done: false}])
            """;
        static OpenUiStageWindow Create() => new(346, 280) { ShowActivated = false, Topmost = false, Left = -5000, Top = -5000 };
        var win = Create();
        var view = (WebView2)win.Content;
        OpenUiValidation? validation = null;
        win.ValidationReceived += result => validation = result;
        win.MergeWorkspaceState(new() { ["day"] = 3 });
        win.Show();
        await win.EnsureReadyAsync().WaitAsync(TimeSpan.FromSeconds(20));
        win.SendRender("Plan", code, false, renderId: 1);
        await Until(() => Task.FromResult(validation != null), "OpenUI validation");
        if (!validation!.HasRoot || validation.Errors.Count > 0) throw new Exception(string.Join(", ",validation.Errors));
        Console.WriteLine($"WebView2 first validated render {Elapsed.ElapsedMilliseconds} ms");
        await Until(async () => await view.ExecuteScriptAsync("!!document.querySelector('.task-row')") == "true", "checklist");
        await view.ExecuteScriptAsync("document.querySelector('.task-row').click()");
        await Until(() => Task.FromResult(win.WidgetState["appleWidgets.items"]?[0]?["done"]?.GetValue<bool>() == true), "state bridge");
        var item = new SavedOpenUiItem { id = "native", title = "Plan", code = code, pinned = true, state = win.WidgetState };
        OpenUiLibraryStore.Save(item);
        win.Close();
        var saved = OpenUiLibraryStore.Load().Single(i=>i.id == item.id);
        if (saved.state?["workspace"]?["day"]?.GetValue<int>() != 3) throw new Exception("Lost workspace state");
        if (!saved.pinned || saved.height.HasValue) throw new Exception("Pin or geometry mismatch");
        var restored = Create();
        restored.Show();
        await restored.EnsureReadyAsync().WaitAsync(TimeSpan.FromSeconds(20));
        restored.RestoreState(saved.state);
        restored.SendRender(saved.title, saved.code, false);
        var copy = (WebView2)restored.Content;
        await Until(async () => await copy.ExecuteScriptAsync("!!document.querySelector('[aria-checked=true]')") == "true", "restored checkbox");
        saved.pinned = false;
        OpenUiLibraryStore.Save(saved);
        if (OpenUiLibraryStore.Load().Single(i=>i.id == item.id).pinned) throw new Exception("Unpin failed");
        var host = new MainWindow();
        host.Attach(restored);
        MainWindow.Open(restored,"force lab");
        await Until(async () => await copy.ExecuteScriptAsync("document.body.innerText.includes('4.60') && document.querySelectorAll('input[type=range]').length === 4") == "true", "force lab");
        await copy.ExecuteScriptAsync("""
            const slider = document.querySelector('input[type=range]');
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(slider, '30');
            slider.dispatchEvent(new Event('input',{bubbles:true}));
            """);
        await Until(async () => await copy.ExecuteScriptAsync("document.body.innerText.includes('At rest')") == "true", "static friction");
        Console.WriteLine("PASS native force lab, 80 N to 30 N");
        var other = Create();
        other.Show();
        host.Attach(other);
        await copy.ExecuteScriptAsync("document.querySelector('[aria-label=\"Focus this widget\"]').click()");
        await Until(() => Task.FromResult(!other.IsVisible),"focus this widget");
        await Until(async () => await copy.ExecuteScriptAsync("!!document.querySelector('[aria-label=\"Restore other widgets\"]')") == "true","restore control");
        await copy.ExecuteScriptAsync("document.querySelector('[aria-label=\"Restore other widgets\"]').click()");
        await Until(() => Task.FromResult(other.IsVisible),"restore other widgets");
        other.Close();
        Console.WriteLine("PASS focus and restore");
        // Exercise the actual menu, WebView2 bridge and library instead of setting the flag directly.
        static async Task ToggleDesktop(WebView2 view, string label)
        {
            await view.ExecuteScriptAsync("""document.querySelector('[aria-label="More actions"]').click()""");
            var button = "[...document.querySelectorAll('.ctx-item')].find(b=>b.textContent.includes('" + label + "'))";
            await Until(async () => await view.ExecuteScriptAsync("!!" + button) == "true", label);
            await view.ExecuteScriptAsync(button + ".click()");
        }
        await ToggleDesktop(copy,"Pin to desktop");
        await Until(() => Task.FromResult(restored.IsPinned), "Pin menu click");
        var pinned = OpenUiLibraryStore.Load().Single(x => x.id == restored.LibraryId);
        if (!pinned.pinned || pinned.code != restored.CurrentCode || pinned.width == null) throw new Exception("Pin wasn't persisted");
        Console.WriteLine("PASS pin from widget menu and read saved state from disk");
        if (restored.Topmost || restored.ShowActivated) throw new Exception("Desktop pinned on top");
        restored.SetDesktopVisible(false);
        if (restored.IsVisible) throw new Exception("Did not hide with foreground app");
        restored.SetDesktopVisible(true);
        if (!restored.IsVisible) throw new Exception("Did not reappear");
        restored.HideWidget();
        restored.SetDesktopVisible(false);
        restored.SetDesktopVisible(true);
        if (restored.IsVisible) throw new Exception("Manual hide lost");
        restored.RevealWidget(false);
        restored.SetDesktopVisible(true);
        if (!restored.IsVisible) throw new Exception("Reveal lost");
        var startup = await new MainWindow().RestoreHidden(pinned.id).WaitAsync(TimeSpan.FromSeconds(4));
        if (startup.IsVisible || startup.Topmost || !startup.IsPinned) throw new Exception("Unexpected startup visibility");
        startup.SetDesktopVisible(true);
        await startup.Mounted.WaitAsync(TimeSpan.FromSeconds(18));
        var startupView = (WebView2)startup.Content;
        await Until(async () => await startupView.ExecuteScriptAsync("document.body.innerText.includes('At rest')") == "true","pinned slider restored");
        startup.Close();
        Console.WriteLine("PASS real pinned library startup and saved slider position");
        var cold = Create();
        cold.SetPinned(true);
        await cold.PrepareWidgetAsync(false).WaitAsync(TimeSpan.FromSeconds(3));
        MainWindow.Open(cold,"calculator");
        if (cold.IsVisible || cold.Topmost) throw new Exception("Startup stole focus");
        cold.SetDesktopVisible(true);
        await cold.Mounted.WaitAsync(TimeSpan.FromSeconds(18));
        var coldView = (WebView2)cold.Content;
        await Until(async () => await coldView.ExecuteScriptAsync("!!document.querySelector('.aw-calc')") == "true","start hidden then reveal");
        cold.Close();
        await ToggleDesktop(copy,"Float above apps");
        await Until(() => Task.FromResult(!restored.IsPinned), "Float menu click");
        if (OpenUiLibraryStore.Load().Single(x => x.id == pinned.id).pinned) throw new Exception("Unpin wasn't persisted");
        OpenUiLibraryStore.Delete(pinned.id);
        if (!restored.Topmost) throw new Exception("Unpin failed to float");
        restored.Topmost = false;
        Console.WriteLine("PASS desktop hide, restore, explicit hide, hidden startup and float");
        if (Environment.GetEnvironmentVariable("ISLAND_TEST_FEEDS") == "1")
        {
            MainWindow.Open(restored,"Show me the weather in Bengaluru");
            await Until(async () => await copy.ExecuteScriptAsync("document.querySelectorAll('.forecast-week button').length===5") == "true","Open-Meteo");
            MainWindow.Open(restored,"Today's trending news");
            await Until(async () => await copy.ExecuteScriptAsync("document.querySelectorAll('.news-list button').length===3") == "true","BBC World");
            Console.WriteLine("PASS live forecast and news");
        }
        restored.SendSavedList(OpenUiLibraryStore.Load());
        restored.SendOpenLibrary();
        await Until(async () => await copy.ExecuteScriptAsync("!!document.querySelector('.library-open svg')") == "true", "saved thumbnail");
        restored.Close();
        OpenUiLibraryStore.Delete(item.id);
        Console.WriteLine($"PASS native edit, save, reopen, unpin and delete in {Elapsed.ElapsedMilliseconds} ms");
    }
}
