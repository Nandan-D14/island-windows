using System.IO;
using System.Management;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Island;

// ---------- Privacy-preserving single-device fingerprint & local-first license verification ----------
class LicenseState
{
    public string LicenseKey { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string InstanceId { get; set; } = "";     // returned by Lemon Squeezy / license server for deactivation
    public string Plan { get; set; } = "Free";       // "Free" or "Pro"
    public bool Active { get; set; }
    public DateTime VerifiedAtUtc { get; set; }
    public string Endpoint { get; set; } = "https://api.lemonsqueezy.com/v1/licenses";

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Island", "license.dat");

    public static LicenseState Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<LicenseState>(Encoding.UTF8.GetString(raw)) ?? new();
        }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this));
            File.WriteAllBytes(FilePath, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        }
        catch { }
    }
}

static class DeviceFingerprint
{
    static string? _cached;

    // One-way SHA-256 hash of local hardware identifiers (never transmits raw serials)
    public static string GetDeviceId()
    {
        if (_cached != null) return _cached;
        var guid = ReadMachineGuid();
        var uuid = ReadSystemUuid();
        var raw = $"Island-Device-v1|{guid}|{uuid}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        _cached = Convert.ToHexString(hash).ToLowerInvariant();
        return _cached;
    }

    // Short readable ID for Settings UI, e.g. ISL-A1B2-C3D4-E5F6
    public static string ShortId()
    {
        var h = GetDeviceId().ToUpperInvariant();
        return $"ISL-{h[..4]}-{h[4..8]}-{h[8..12]}";
    }

    static string ReadMachineGuid()
    {
        try
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid")?.ToString()?.Trim() ?? "";
        }
        catch { return ""; }
    }

    static string ReadSystemUuid()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT UUID FROM Win32_ComputerSystemProduct");
            foreach (var obj in searcher.Get())
            {
                var u = obj["UUID"]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(u) && !u.StartsWith("FFFF", StringComparison.OrdinalIgnoreCase))
                    return u;
            }
        }
        catch { }
        return Environment.MachineName;
    }
}

public partial class MainWindow
{
    LicenseState _lic = new();
    static readonly TimeSpan LicenseGracePeriod = TimeSpan.FromDays(7);
    static readonly HttpClient LicHttp = new() { Timeout = TimeSpan.FromSeconds(12) };

    public bool IsProActive =>
        _lic.Active
        && string.Equals(_lic.DeviceId, DeviceFingerprint.GetDeviceId(), StringComparison.Ordinal)
        && (DateTime.UtcNow - _lic.VerifiedAtUtc) <= LicenseGracePeriod;

    void InitLicense()
    {
        _lic = LicenseState.Load();
        // If a license.dat was copied from another machine, clear its active flag immediately
        if (_lic.Active && !string.Equals(_lic.DeviceId, DeviceFingerprint.GetDeviceId(), StringComparison.Ordinal))
        {
            _lic.Active = false;
            _lic.Save();
        }
        RenderLicenseUi();
        // Background silent re-verification if active and older than 24 hours
        if (_lic.Active && !string.IsNullOrEmpty(_lic.LicenseKey) && (DateTime.UtcNow - _lic.VerifiedAtUtc) > TimeSpan.FromHours(24))
            _ = ValidateLicenseSilently();
    }

    void RenderLicenseUi()
    {
        if (LicDeviceIdText == null) return;
        LicDeviceIdText.Text = DeviceFingerprint.ShortId();
        var pro = IsProActive;
        if (pro)
        {
            var daysAgo = Math.Max(0, (int)(DateTime.UtcNow - _lic.VerifiedAtUtc).TotalDays);
            LicStatusText.Text = $"Pro · Active on this PC{(daysAgo > 0 ? $" · verified {daysAgo}d ago" : "")}";
            LicStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
            LicActivateBtn.Content = "Deactivate";
            LicKeyBox.IsEnabled = false;
            LicKeyBox.Text = MaskKey(_lic.LicenseKey);
        }
        else
        {
            LicStatusText.Text = string.IsNullOrEmpty(_lic.LicenseKey)
                ? "Free (BYOK) · All personal data stored locally"
                : "License inactive or offline grace expired";
            LicStatusText.Foreground = (Brush)FindResource("Dim");
            LicActivateBtn.Content = "Activate";
            LicKeyBox.IsEnabled = true;
        }
    }

    static string MaskKey(string key)
    {
        if (key.Length <= 8) return new string('•', key.Length);
        return key[..4] + "••••" + key[^4..];
    }

    void OnCopyDeviceId(object s, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DeviceFingerprint.ShortId());
            ShowToast("Device ID copied", Colors.White);
        }
        catch { }
    }

    async void OnLicenseAction(object s, RoutedEventArgs e)
    {
        if (IsProActive)
        {
            await DeactivateLicense();
            return;
        }
        var key = LicKeyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            LicMsgText.Text = "Enter a license key first.";
            return;
        }
        await ActivateLicense(key);
    }

    async Task ActivateLicense(string key)
    {
        LicActivateBtn.IsEnabled = false;
        LicMsgText.Text = "Verifying with license server…";
        try
        {
            var deviceId = DeviceFingerprint.GetDeviceId();
            var endpoint = string.IsNullOrWhiteSpace(_lic.Endpoint)
                ? "https://api.lemonsqueezy.com/v1/licenses"
                : _lic.Endpoint.TrimEnd('/');

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["license_key"] = key,
                ["instance_name"] = DeviceFingerprint.ShortId() + ":" + deviceId[..16]
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint + "/activate") { Content = content };
            req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

            using var res = await LicHttp.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            var node = JsonNode.Parse(body);
            var activated = node?["activated"]?.GetValue<bool>() == true || node?["valid"]?.GetValue<bool>() == true;
            if (!res.IsSuccessStatusCode || !activated)
            {
                var err = node?["error"]?.GetValue<string>() ?? $"Activation failed ({(int)res.StatusCode})";
                LicMsgText.Text = err;
                return;
            }

            _lic.LicenseKey = key;
            _lic.DeviceId = deviceId;
            _lic.InstanceId = node?["instance"]?["id"]?.GetValue<string>() ?? "";
            _lic.Plan = "Pro";
            _lic.Active = true;
            _lic.VerifiedAtUtc = DateTime.UtcNow;
            _lic.Save();

            EndTyping();
            LicMsgText.Text = "Activated for this PC.";
            RenderLicenseUi();
            ShowToast("Island Pro activated on this PC", Color.FromRgb(0x30, 0xD1, 0x58));
        }
        catch (Exception ex)
        {
            LicMsgText.Text = "Could not reach license server: " + ex.Message;
        }
        finally
        {
            LicActivateBtn.IsEnabled = true;
        }
    }

    async Task DeactivateLicense()
    {
        LicActivateBtn.IsEnabled = false;
        LicMsgText.Text = "Deactivating this PC…";
        try
        {
            if (!string.IsNullOrEmpty(_lic.LicenseKey) && !string.IsNullOrEmpty(_lic.InstanceId))
            {
                var endpoint = string.IsNullOrWhiteSpace(_lic.Endpoint)
                    ? "https://api.lemonsqueezy.com/v1/licenses"
                    : _lic.Endpoint.TrimEnd('/');
                using var content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["license_key"] = _lic.LicenseKey,
                    ["instance_id"] = _lic.InstanceId
                });
                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint + "/deactivate") { Content = content };
                req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
                using var _ = await LicHttp.SendAsync(req);
            }
        }
        catch { /* still clear local activation even if offline */ }
        finally
        {
            _lic.Active = false;
            _lic.LicenseKey = "";
            _lic.InstanceId = "";
            _lic.Plan = "Free";
            _lic.Save();
            LicKeyBox.Clear();
            LicMsgText.Text = "Deactivated. You can now activate on another PC.";
            RenderLicenseUi();
            LicActivateBtn.IsEnabled = true;
        }
    }

    async Task ValidateLicenseSilently()
    {
        try
        {
            var endpoint = string.IsNullOrWhiteSpace(_lic.Endpoint)
                ? "https://api.lemonsqueezy.com/v1/licenses"
                : _lic.Endpoint.TrimEnd('/');
            var form = new Dictionary<string, string> { ["license_key"] = _lic.LicenseKey };
            if (!string.IsNullOrEmpty(_lic.InstanceId)) form["instance_id"] = _lic.InstanceId;

            using var content = new FormUrlEncodedContent(form);
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint + "/validate") { Content = content };
            req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

            using var res = await LicHttp.SendAsync(req);
            var node = JsonNode.Parse(await res.Content.ReadAsStringAsync());
            if (res.IsSuccessStatusCode && node?["valid"]?.GetValue<bool>() == true)
            {
                _lic.VerifiedAtUtc = DateTime.UtcNow;
                _lic.Save();
            }
            else if (res.IsSuccessStatusCode && node?["valid"]?.GetValue<bool>() == false)
            {
                _lic.Active = false;
                _lic.Save();
            }
            Dispatcher.Invoke(RenderLicenseUi);
        }
        catch
        {
            // Offline: keep using cached DPAPI license until LicenseGracePeriod expires
        }
    }
}
