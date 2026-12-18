using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Island;

// ---------- Privacy-preserving single-device fingerprint & signed offline license verification ----------
class LicenseState
{
    public string LicenseKey { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string InstanceId { get; set; } = "";     // Dodo Payments lki_... instance ID for deactivation
    public string TokenPayload { get; set; } = "";   // Base64Url JSON payload signed by license worker
    public string TokenSig { get; set; } = "";       // Base64Url ECDSA P-256 signature (IEEE P1363)
    public string Plan { get; set; } = "Free";       // "Free" or "Pro"
    public bool Active { get; set; }
    public DateTime VerifiedAtUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }        // Clock-rollback detection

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

sealed class SignedLicenseClaims
{
    [JsonPropertyName("device_id")] public string DeviceId { get; set; } = "";
    [JsonPropertyName("instance_id")] public string InstanceId { get; set; } = "";
    [JsonPropertyName("plan")] public string Plan { get; set; } = "";
    [JsonPropertyName("iat")] public long Iat { get; set; }
    [JsonPropertyName("exp")] public long Exp { get; set; }
}

static class DeviceFingerprint
{
    static string? _cached;

    // One-way SHA-256 hash of local hardware identifiers (never transmits raw serials)
    public static string GetDeviceId()
    {
        if (_cached != null) return _cached;
        var guid = ReadMachineGuid();
        var uuid = ReadWmiValue("SELECT UUID FROM Win32_ComputerSystemProduct", "UUID");
        var board = ReadWmiValue("SELECT SerialNumber FROM Win32_BaseBoard", "SerialNumber");
        var raw = $"Island-Device-v2|{guid}|{uuid}|{board}";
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

    static string ReadWmiValue(string query, string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            foreach (var obj in searcher.Get())
            {
                var val = obj[property]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(val)
                    && !val.StartsWith("FFFF", StringComparison.OrdinalIgnoreCase)
                    && !val.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
                    && !val.Equals("Default string", StringComparison.OrdinalIgnoreCase))
                    return val;
            }
        }
        catch { }
        return "";
    }
}

public partial class MainWindow
{
    // Paste your deployed Cloudflare Worker URL (from `npx wrangler deploy`)
    const string LicenseServerUrl = "";

    // Paste your Dodo Payments product checkout link from the Dodo dashboard
    const string CheckoutUrl = "";

    // Run `node license-worker/generate-keys.mjs` and paste the printed PUBLIC KEY PEM here
    const string SigningPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        REPLACE_WITH_YOUR_ECDSA_P256_PUBLIC_KEY
        -----END PUBLIC KEY-----
        """;

    LicenseState _lic = new();
    bool _clockTampered;
    static readonly HttpClient LicHttp = new() { Timeout = TimeSpan.FromSeconds(12) };

    public bool IsProActive
    {
        get
        {
            if (!_lic.Active || _clockTampered) return false;
            if (!TryVerifySignedToken(_lic.TokenPayload, _lic.TokenSig, out var claims)) return false;
            if (!string.Equals(claims.DeviceId, DeviceFingerprint.GetDeviceId(), StringComparison.Ordinal)) return false;
            if (!string.Equals(claims.Plan, "Pro", StringComparison.Ordinal)) return false;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return now <= claims.Exp && now >= claims.Iat - 600;
        }
    }

    static bool TryVerifySignedToken(string payloadB64Url, string sigB64Url, out SignedLicenseClaims claims)
    {
        claims = new();
        if (string.IsNullOrWhiteSpace(payloadB64Url) || string.IsNullOrWhiteSpace(sigB64Url)) return false;
        if (SigningPublicKeyPem.Contains("REPLACE_WITH_YOUR")) return false;
        try
        {
            var payloadBytes = Base64UrlDecode(payloadB64Url);
            var sigBytes = Base64UrlDecode(sigB64Url);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(SigningPublicKeyPem);
            if (!ecdsa.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return false;

            var parsed = JsonSerializer.Deserialize<SignedLicenseClaims>(payloadBytes);
            if (parsed == null) return false;
            claims = parsed;
            return true;
        }
        catch { return false; }
    }

    static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }

    void InitLicense()
    {
        _lic = LicenseState.Load();
        var now = DateTime.UtcNow;

        // Detect Windows clock rollback used to bypass offline token expiry
        if (_lic.LastSeenUtc != default && now < _lic.LastSeenUtc - TimeSpan.FromMinutes(10))
        {
            _clockTampered = true;
        }
        else
        {
            _clockTampered = false;
            if (now > _lic.LastSeenUtc)
            {
                _lic.LastSeenUtc = now;
                if (_lic.Active) _lic.Save();
            }
        }

        // If a license.dat was copied from another machine, clear its active flag immediately
        if (_lic.Active && !string.Equals(_lic.DeviceId, DeviceFingerprint.GetDeviceId(), StringComparison.Ordinal))
        {
            _lic.Active = false;
            _lic.TokenPayload = "";
            _lic.TokenSig = "";
            _lic.Save();
        }

        RenderLicenseUi();

        // Background silent re-verification if active and older than 24 hours (or if clock rollback was detected)
        if (_lic.Active && !string.IsNullOrEmpty(_lic.LicenseKey)
            && (_clockTampered || (now - _lic.VerifiedAtUtc) > TimeSpan.FromHours(24)))
        {
            _ = ValidateLicenseSilently();
        }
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
            if (LicBuyBtn != null) LicBuyBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            LicStatusText.Text = _clockTampered
                ? "System clock changed — reconnect to re-verify"
                : string.IsNullOrEmpty(_lic.LicenseKey)
                    ? "Free (BYOK) · All personal data stored locally"
                    : "License inactive or offline grace expired";
            LicStatusText.Foreground = (Brush)FindResource("Dim");
            LicActivateBtn.Content = "Activate";
            LicKeyBox.IsEnabled = true;
            if (LicBuyBtn != null) LicBuyBtn.Visibility = Visibility.Visible;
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

    void OnBuyPro(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CheckoutUrl))
        {
            LicMsgText.Text = "Checkout URL is not configured yet in License.cs.";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(CheckoutUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LicMsgText.Text = "Could not open checkout: " + ex.Message;
        }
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
        if (string.IsNullOrWhiteSpace(LicenseServerUrl))
        {
            LicMsgText.Text = "License server URL is not configured yet in License.cs.";
            return;
        }

        LicActivateBtn.IsEnabled = false;
        LicMsgText.Text = "Verifying with license server…";
        try
        {
            var deviceId = DeviceFingerprint.GetDeviceId();
            var payloadJson = JsonSerializer.Serialize(new
            {
                license_key = key,
                device_id = deviceId,
                device_label = DeviceFingerprint.ShortId()
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, LicenseServerUrl.TrimEnd('/') + "/activate")
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };

            using var res = await LicHttp.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            var node = JsonNode.Parse(body);
            var activated = node?["activated"]?.GetValue<bool>() == true;
            var tokenPayload = node?["token"]?["payload"]?.GetValue<string>() ?? "";
            var tokenSig = node?["token"]?["sig"]?.GetValue<string>() ?? "";

            if (!res.IsSuccessStatusCode || !activated)
            {
                var err = node?["error"]?.GetValue<string>() ?? $"Activation failed ({(int)res.StatusCode})";
                LicMsgText.Text = err;
                return;
            }

            if (!TryVerifySignedToken(tokenPayload, tokenSig, out var claims)
                || !string.Equals(claims.DeviceId, deviceId, StringComparison.Ordinal))
            {
                LicMsgText.Text = "License signature verification failed.";
                return;
            }

            _clockTampered = false;
            _lic.LicenseKey = key;
            _lic.DeviceId = deviceId;
            _lic.InstanceId = node?["instance_id"]?.GetValue<string>() ?? claims.InstanceId;
            _lic.TokenPayload = tokenPayload;
            _lic.TokenSig = tokenSig;
            _lic.Plan = "Pro";
            _lic.Active = true;
            _lic.VerifiedAtUtc = DateTime.UtcNow;
            _lic.LastSeenUtc = DateTime.UtcNow;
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
            if (!string.IsNullOrWhiteSpace(LicenseServerUrl)
                && !string.IsNullOrEmpty(_lic.LicenseKey)
                && !string.IsNullOrEmpty(_lic.InstanceId))
            {
                var payloadJson = JsonSerializer.Serialize(new
                {
                    license_key = _lic.LicenseKey,
                    device_id = DeviceFingerprint.GetDeviceId(),
                    instance_id = _lic.InstanceId
                });
                using var req = new HttpRequestMessage(HttpMethod.Post, LicenseServerUrl.TrimEnd('/') + "/deactivate")
                {
                    Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
                };
                using var _ = await LicHttp.SendAsync(req);
            }
        }
        catch { /* still clear local activation even if offline */ }
        finally
        {
            _lic.Active = false;
            _lic.LicenseKey = "";
            _lic.InstanceId = "";
            _lic.TokenPayload = "";
            _lic.TokenSig = "";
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
        if (string.IsNullOrWhiteSpace(LicenseServerUrl)) return;
        try
        {
            var deviceId = DeviceFingerprint.GetDeviceId();
            var payloadJson = JsonSerializer.Serialize(new
            {
                license_key = _lic.LicenseKey,
                device_id = deviceId,
                instance_id = _lic.InstanceId
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, LicenseServerUrl.TrimEnd('/') + "/validate")
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };

            using var res = await LicHttp.SendAsync(req);
            var node = JsonNode.Parse(await res.Content.ReadAsStringAsync());
            if (res.IsSuccessStatusCode && node?["valid"]?.GetValue<bool>() == true)
            {
                var tokenPayload = node?["token"]?["payload"]?.GetValue<string>() ?? "";
                var tokenSig = node?["token"]?["sig"]?.GetValue<string>() ?? "";
                if (TryVerifySignedToken(tokenPayload, tokenSig, out var claims)
                    && string.Equals(claims.DeviceId, deviceId, StringComparison.Ordinal))
                {
                    _clockTampered = false;
                    _lic.TokenPayload = tokenPayload;
                    _lic.TokenSig = tokenSig;
                    _lic.VerifiedAtUtc = DateTime.UtcNow;
                    _lic.LastSeenUtc = DateTime.UtcNow;
                    _lic.Save();
                }
            }
            else if (res.IsSuccessStatusCode && node?["valid"]?.GetValue<bool>() == false)
            {
                _lic.Active = false;
                _lic.TokenPayload = "";
                _lic.TokenSig = "";
                _lic.Save();
            }
            Dispatcher.Invoke(RenderLicenseUi);
        }
        catch
        {
            // Offline: keep using signed DPAPI token until its exp timestamp expires
        }
    }
}
