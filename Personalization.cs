using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Island;

// ---------- Local-only AI Personalization Profile (%APPDATA%\Island\profile.json) ----------
class UserProfile
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";               // e.g. "Software developer", "Student"
    public string Tone { get; set; } = "Friendly";       // Friendly · Concise · Professional · Playful
    public string Language { get; set; } = "";           // e.g. "English, Kannada"
    public string CustomInstructions { get; set; } = ""; // free-form instructions

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Island", "profile.json");

    public static UserProfile Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UserProfile>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

public partial class MainWindow
{
    UserProfile _profile = new();
    bool _profileBinding;

    void LoadProfile()
    {
        _profile = UserProfile.Load();
        RenderProfileUi();
    }

    string ProfilePrompt()
    {
        var sb = new StringBuilder();
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_profile.Name)) parts.Add($"User's name: {_profile.Name.Trim()}");
        if (!string.IsNullOrWhiteSpace(_profile.Role)) parts.Add($"Role/context: {_profile.Role.Trim()}");
        if (!string.IsNullOrWhiteSpace(_profile.Language)) parts.Add($"Preferred language(s): {_profile.Language.Trim()}");

        var toneHint = _profile.Tone switch
        {
            "Concise" => "Be ultra-concise and direct; skip filler words.",
            "Professional" => "Keep a polished, structured, professional tone.",
            "Playful" => "Be witty, lively, and playful while staying helpful.",
            _ => ""
        };
        if (toneHint != "") parts.Add(toneHint);
        if (!string.IsNullOrWhiteSpace(_profile.CustomInstructions))
            parts.Add($"Custom instructions from user: {_profile.CustomInstructions.Trim()}");

        if (parts.Count == 0) return "";
        sb.Append(" Personalization (stored locally): ");
        sb.Append(string.Join(". ", parts));
        sb.Append('.');
        return sb.ToString();
    }

    void RenderProfileUi()
    {
        if (ProfNameBox == null) return;
        _profileBinding = true;
        try
        {
            ProfNameBox.Text = _profile.Name;
            ProfRoleBox.Text = _profile.Role;
            ProfLangBox.Text = _profile.Language;
            ProfInstrBox.Text = _profile.CustomInstructions;
            if (ProfToneRow != null)
            {
                foreach (var child in ProfToneRow.Children.OfType<Button>())
                {
                    var active = string.Equals(child.CommandParameter as string, _profile.Tone, StringComparison.OrdinalIgnoreCase);
                    child.Tag = active ? "on" : null;
                }
            }
        }
        finally { _profileBinding = false; }
    }

    void SaveProfileFromUi()
    {
        if (_profileBinding || ProfNameBox == null) return;
        _profile.Name = ProfNameBox.Text.Trim();
        _profile.Role = ProfRoleBox.Text.Trim();
        _profile.Language = ProfLangBox.Text.Trim();
        _profile.CustomInstructions = ProfInstrBox.Text.Trim();
        _profile.Save();
    }

    void OnProfileLostFocus(object s, RoutedEventArgs e)
    {
        SaveProfileFromUi();
        EndTyping();
    }

    void OnProfileKeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && s != ProfInstrBox)
        {
            SaveProfileFromUi();
            EndTyping();
            ShowToast("Personalization saved locally", Colors.White);
            e.Handled = true;
        }
    }

    void OnProfileTonePick(object s, RoutedEventArgs e)
    {
        if (s is Button b && b.CommandParameter is string tone)
        {
            _profile.Tone = tone;
            _profile.Save();
            RenderProfileUi();
        }
    }

    void OnProfileClear(object s, RoutedEventArgs e)
    {
        _profile = new();
        _profile.Save();
        RenderProfileUi();
        ShowToast("Personalization cleared", Colors.White);
    }

    void OnAddMemoryClick(object s, RoutedEventArgs e) => AddMemoryFromInput();

    void OnAddMemoryKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddMemoryFromInput(); e.Handled = true; }
    }

    void AddMemoryFromInput()
    {
        if (MemAddBox == null) return;
        var fact = MemAddBox.Text.Trim();
        if (fact == "") return;
        if (!_memory.Contains(fact, StringComparer.OrdinalIgnoreCase))
        {
            _memory.Add(fact);
            SaveMemory();
        }
        MemAddBox.Clear();
        EndTyping();
        ShowToast("Saved to local memory", Colors.White);
    }
}
