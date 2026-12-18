using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island;

internal sealed record QuickAnswer(string[] Choices, string Text);

internal partial class QuickQuestion : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    readonly TaskCompletionSource<QuickAnswer?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<QuickAnswer?> Result => _result.Task;
    readonly bool _multiple;
    QuickAnswer? _answer;
    bool _changing;

    public QuickQuestion(string prompt, string[] choices, bool multiple = false, bool local = false,
        string? hint = null, string? badge = null, string? action = null)
    {
        InitializeComponent();
        _multiple = multiple;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 20);
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + 64;
        Choices.MaxHeight = Math.Clamp(area.Height - 355, 84, 264);
        SourceLabel.Text = local ? "Island  /  Widget setup" : "Island  /  Reply to Gemini";
        Badge.Text = badge ?? (choices.Length == 0 ? "Text" : multiple ? "Select one or more" : "Select one");
        Prompt.Text = prompt;
        Hint.Text = hint ?? (choices.Length == 0 ? "Type your answer below." :
            multiple ? "Choose any that apply or add your own." : "Pick an option or type your own answer.");
        TextFrame.Visibility = local && choices.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        Placeholder.Text = choices.Length == 0 ? "Type your answer…" : multiple ? "Add another answer…" : "Write a different answer…";
        Submit.Content = action ?? (local ? "Continue" : "Send answer");
        AutomationProperties.SetName(Answer, prompt);
        foreach (var text in choices)
        {
            ToggleButton option = multiple ? new CheckBox() : new RadioButton { GroupName = "answer", Tag = "single" };
            option.Content = text;
            option.Style = (Style)FindResource("Choice");
            option.Checked += (_, _) => Update(false);
            option.Unchecked += (_, _) => Update(false);
            Options.Children.Add(option);
        }
        Answer.TextChanged += (_, _) => Update(true);
        Answer.GotKeyboardFocus += (_, _) => TextFrame.BorderBrush = Brushes.Aquamarine;
        Answer.LostKeyboardFocus += (_, _) => TextFrame.BorderBrush = Brushes.SlateGray;
        Update(false);
        SourceInitialized += (_, _) => SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        Loaded += (_, _) =>
        {
            Top = Math.Max(area.Top + 6, Math.Min(Top, area.Bottom - ActualHeight - 10));
            if (choices.Length == 0) Answer.Focus();
            else Options.Children[0].Focus();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key == Key.Enter && Submit.IsEnabled && Keyboard.FocusedElement is not Button)
            { e.Handled = true; Confirm(this, e); }
        };
        Closed += (_, _) => _result.TrySetResult(_answer);
    }

    IEnumerable<ToggleButton> Selected => Options.Children.OfType<ToggleButton>().Where(b => b.IsChecked == true);

    void Update(bool typed)
    {
        if (_changing) return;
        _changing = true;
        if (!_multiple && !string.IsNullOrWhiteSpace(Answer.Text))
        {
            if (typed) foreach (var b in Selected.ToArray()) b.IsChecked = false;
            else if (Selected.Any()) Answer.Clear();
        }
        Placeholder.Visibility = Answer.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        Submit.IsEnabled = Selected.Any() || !string.IsNullOrWhiteSpace(Answer.Text);
        _changing = false;
    }

    void Confirm(object sender, RoutedEventArgs e)
    {
        if (!Submit.IsEnabled) return;
        _answer = new QuickAnswer(Selected.Select(b => (string)b.Content).ToArray(), Answer.Text.Trim());
        Close();
    }
    void CancelClick(object sender, RoutedEventArgs e) => Close();
    void DragHeader(object sender, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
}
