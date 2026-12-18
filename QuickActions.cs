using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Diagnostics;

namespace Island;

public partial class MainWindow
{
    async Task ListenForAgentRequests()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Island");
        var name = "Island." + Guid.NewGuid().ToString("N");
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, "permission.pipe"), name);
                await pipe.WaitForConnectionAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                using var reader = new StreamReader(pipe);
                var line = await reader.ReadLineAsync(timeout.Token);
                if (line == null || line.Length > 65536) continue;
                using var doc = JsonDocument.Parse(line);
                var request = doc.RootElement;
                var agent = request.GetProperty("agent").GetString();
                if (agent is not ("Claude Code" or "Codex")) continue;
                var tool = request.GetProperty("tool").GetString();
                var detail = request.GetProperty("detail").GetRawText();
                var result = await Dispatcher.InvokeAsync(async () =>
                {
                    if (_askOn) return "fallback";
                    var decision = AskUser(tool ?? "Tool request", "Review the folder and full input below.", "terminal", agent, detail);
                    return await decision ? "allow" : "deny";
                }).Task.Unwrap();
                await pipe.WriteAsync(System.Text.Encoding.UTF8.GetBytes(result), timeout.Token);
            }
            catch (Exception) { await Task.Delay(500); }
        }
    }

    FrameworkElement WhatsAppReply(NotifItem item)
    {
        var reply = new Button { Content = "Reply", Style = (Style)FindResource("Chip"), HorizontalAlignment = HorizontalAlignment.Left };
        reply.Click += (_, _) =>
        {
            var draft = new TextBox { Style = (Style)FindResource("Input"), Tag = "Message", MinHeight = 36 };
            var send = new Button { Content = "Send", Style = (Style)FindResource("Chip"), IsEnabled = false };
            var status = new TextBlock { Text = item.Body, TextWrapping = TextWrapping.Wrap, MaxHeight = 60 };
            var dialog = new Window
            {
                Owner = this, Title = "WhatsApp · " + item.Title, Width = 400, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
                Background = System.Windows.Media.Brushes.Black, Foreground = System.Windows.Media.Brushes.White,
                Content = new StackPanel { Margin = new Thickness(16), Children = { status, draft, send } }
            };
            draft.TextChanged += (_, _) => send.IsEnabled = !string.IsNullOrWhiteSpace(draft.Text);
            dialog.Loaded += (_, _) => draft.Focus();
            send.Click += async (_, _) =>
            {
                string message = draft.Text;
                send.IsEnabled = draft.IsEnabled = false;
                status.Text = "Looking for the WhatsApp reply box…";
                try
                {
                    if (!await Task.Run(() => ReplyInWindows(item, message)))
                    {
                        await PressKeys("win+n", 1);
                        await Task.Delay(650);
                        if (!await Task.Run(() => ReplyInWindows(item, message)))
                            throw new InvalidOperationException();
                    }
                    dialog.Close();
                }
                catch
                {
                    status.Text = "Check WhatsApp before retrying. Windows couldn’t confirm the reply. Your draft is here.";
                    send.IsEnabled = draft.IsEnabled = true;
                }
            };
            dialog.ShowDialog();
        };
        return reply;
    }

    static bool ReplyInWindows(NotifItem item, string message)
    {
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
        var matches = new List<AutomationElement>();
        foreach (AutomationElement window in windows)
        {
            if (window.Current.ProcessId <= 0 || window.Current.IsOffscreen) continue;
            using var process = Process.GetProcessById(window.Current.ProcessId);
            if (process.ProcessName is not ("ShellExperienceHost" or "ShellHost")) continue;
            var cards = window.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            foreach (AutomationElement card in cards)
            {
                var labels = card.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                    .Cast<AutomationElement>().Select(x => x.Current.Name).ToArray();
                if (labels.Contains(item.Title) && labels.Contains(item.Body) &&
                    (labels.Contains("WhatsApp") || card.Current.Name.Contains("WhatsApp")))
                    matches.Add(card);
            }
        }
        if (matches.Count != 1) return false;
        var target = matches[0];
        AutomationElement? Edit() => target.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        var edit = Edit();
        if (edit == null)
        {
            var expand = target.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsExpandCollapsePatternAvailableProperty, true)) ?? target;
            if (expand.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var pattern))
                ((ExpandCollapsePattern)pattern).Expand();
            Thread.Sleep(180);
            edit = Edit();
        }
        if (edit == null || !edit.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) return false;
        var input = (ValuePattern)value;
        if (input.Current.Value.Length > 0) throw new InvalidOperationException();
        input.SetValue(message);
        var button = target.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>().Single(b => b.Current.Name is "Send" or "Send message" or "Reply");
        if (input.Current.Value != message) throw new InvalidOperationException();
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        return true;
    }
}
