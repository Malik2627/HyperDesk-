using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

public sealed class ActivityLogItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
}

public sealed class PairedDeviceInfo
{
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("adbSerial")] public string? AdbSerial { get; set; }
    [JsonPropertyName("route")] public string Route { get; set; } = "Wi-Fi";
    [JsonPropertyName("ip")] public string Ip { get; set; } = "";
    [JsonPropertyName("pairedAt")] public long PairedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    [JsonPropertyName("lastSeen")] public long LastSeen { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    [JsonPropertyName("isOnline")] public bool IsOnline { get; set; } = true;
}

public sealed class PairingSecurityService
{
    private static readonly List<ActivityLogItem> ActivityLogs = [];
    private static readonly Lock LogLock = new();

    private static readonly string PairedDevicePath = Path.Combine(AppPaths.ConfigDir, "paired_device.json");
    private static PairedDeviceInfo? _currentPairedDevice;
    private static readonly Lock DeviceLock = new();

    private string _currentRotatingToken = "";
    private long _rotatingExpiresAt = 0;
    private readonly Lock _tokenLock = new();

    public static string PcModel { get; } = ReadPcModel();
    public static string PcDisplayName => string.IsNullOrWhiteSpace(PcModel)
        ? Environment.MachineName
        : $"{Environment.MachineName} · {PcModel}";

    private static string ReadPcModel()
    {
        if (!OperatingSystem.IsWindows()) return "";
        try
        {
#if WINDOWS
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var fam = key?.GetValue("SystemFamily")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(fam) && !fam.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase) && !fam.Equals("Default string", StringComparison.OrdinalIgnoreCase))
                return fam;
            var prod = key?.GetValue("SystemProductName")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(prod) && !prod.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase) && !prod.Equals("Default string", StringComparison.OrdinalIgnoreCase))
                return prod.Split('_')[0].Trim();
#endif
        }
        catch { }
        return "";
    }

    static PairingSecurityService()
    {
        LoadPairedDevice();
    }

    private static void LoadPairedDevice()
    {
        try
        {
            if (File.Exists(PairedDevicePath))
            {
                var json = File.ReadAllText(PairedDevicePath);
                _currentPairedDevice = JsonSerializer.Deserialize<PairedDeviceInfo>(json);
            }
        }
        catch { }
    }

    private static void SavePairedDevice()
    {
        try
        {
            if (_currentPairedDevice != null)
            {
                var json = JsonSerializer.Serialize(_currentPairedDevice, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(PairedDevicePath, json);
            }
            else if (File.Exists(PairedDevicePath))
            {
                File.Delete(PairedDevicePath);
            }
        }
        catch { }
    }

    public static bool HasPairedDevice()
    {
        lock (DeviceLock) return _currentPairedDevice != null && !string.IsNullOrEmpty(_currentPairedDevice.DeviceId);
    }

    public static PairedDeviceInfo? GetPairedDevice()
    {
        lock (DeviceLock)
        {
            if (_currentPairedDevice != null)
            {
                // Check if seen in last 15s
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _currentPairedDevice.IsOnline = (now - _currentPairedDevice.LastSeen) < 15_000;
            }
            return _currentPairedDevice;
        }
    }

    public static bool IsAuthorized(string? deviceId)
    {
        lock (DeviceLock)
        {
            if (_currentPairedDevice == null) return false; // Must pair first via QR code!
            if (string.IsNullOrWhiteSpace(deviceId)) return false;
            return string.Equals(_currentPairedDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static bool PairDevice(string deviceId, string deviceName, string model, string route, string ip, string? adbSerial = null)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        lock (DeviceLock)
        {
            if (_currentPairedDevice != null && !string.IsNullOrEmpty(_currentPairedDevice.DeviceId)
                && !string.Equals(_currentPairedDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return false; // Locked to existing paired phone until unlinked
            }
            _currentPairedDevice = new PairedDeviceInfo
            {
                DeviceId = deviceId,
                DeviceName = string.IsNullOrWhiteSpace(deviceName) ? (string.IsNullOrWhiteSpace(model) ? "Android phone" : model) : deviceName,
                Model = model,
                AdbSerial = adbSerial ?? _currentPairedDevice?.AdbSerial,
                Route = route,
                Ip = ip,
                PairedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                LastSeen = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                IsOnline = true
            };
            SavePairedDevice();
            LogActivity("Security", $"Linked device '{_currentPairedDevice.DeviceName}' ({model}) via {route}");
            return true;
        }
    }

    public static void SetAdbSerial(string deviceId, string adbSerial)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(adbSerial)) return;
        lock (DeviceLock)
        {
            if (_currentPairedDevice != null && string.Equals(_currentPairedDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
                && _currentPairedDevice.AdbSerial != adbSerial)
            {
                _currentPairedDevice.AdbSerial = adbSerial;
                SavePairedDevice();
            }
        }
    }

    public static void UnlinkDevice()
    {
        lock (DeviceLock)
        {
            if (_currentPairedDevice != null)
            {
                var name = _currentPairedDevice.DeviceName;
                _currentPairedDevice = null;
                SavePairedDevice();
                ApprovalStore.ResetPhoneSeen();
                LogActivity("Security", $"Unlinked and removed device '{name}'. Ready for new device to pair.");
            }
        }
    }

    public static void UpdateHeartbeat(string deviceId, string route, string ip)
    {
        lock (DeviceLock)
        {
            if (_currentPairedDevice != null && !string.IsNullOrEmpty(deviceId)
                && string.Equals(_currentPairedDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                _currentPairedDevice.LastSeen = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _currentPairedDevice.Route = route;
                _currentPairedDevice.Ip = ip;
                _currentPairedDevice.IsOnline = true;
            }
        }
    }

    public static void LogActivity(string category, string detail)
    {
        lock (LogLock)
        {
            ActivityLogs.Insert(0, new ActivityLogItem
            {
                Category = category,
                Detail = detail
            });
            if (ActivityLogs.Count > 100) ActivityLogs.RemoveAt(ActivityLogs.Count - 1);
        }
    }

    public static IReadOnlyList<ActivityLogItem> GetRecentActivities()
    {
        lock (LogLock)
        {
            return ActivityLogs.Take(50).ToList();
        }
    }

    public object GetRotatingQrPayload(ConfigStore cfg, int lanPort, bool forceRefresh = false, bool lanActive = true)
    {
        lock (_tokenLock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (forceRefresh || string.IsNullOrEmpty(_currentRotatingToken) || now >= _rotatingExpiresAt - 5_000)
            {
                _currentRotatingToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                _rotatingExpiresAt = now + 90_000;
            }

            var lanConfigured = cfg.Get().Lan.Enabled;
            var addresses = Lan.Addresses().ToList();
            var host = addresses.FirstOrDefault() ?? "127.0.0.1";
            var certFingerprint = "";
            if (lanActive)
            {
                try { certFingerprint = Lan.Fingerprint(Lan.Certificate()); } catch { }
            }

            var paired = GetPairedDevice();
            var qrJson = JsonSerializer.Serialize(new
            {
                app = "HyperDesk",
                name = PcDisplayName,
                hosts = addresses,
                port = lanPort,
                pin = certFingerprint,
                token = _currentRotatingToken
            });
            var qrSvg = QrCodeSvg.GenerateSvg(qrJson);

            var payload = new
            {
                app = "HyperDesk",
                name = PcDisplayName,
                machineName = Environment.MachineName,
                pcModel = PcModel,
                host,
                hosts = addresses,
                port = lanPort,
                lanActive,
                lanConfigured,
                token = _currentRotatingToken,
                code = _currentRotatingToken.Length >= 6 ? _currentRotatingToken[..6].ToUpperInvariant() : "",
                pin = certFingerprint,
                qrData = qrJson,
                qrSvg,
                expiresIn = Math.Max(0, (int)((_rotatingExpiresAt - now) / 1000)),
                hasPairedDevice = paired != null,
                pairedDeviceName = paired?.DeviceName
            };

            return payload;
        }
    }

    public bool VerifyRotatingToken(string token)
    {
        lock (_tokenLock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (string.IsNullOrEmpty(_currentRotatingToken) || now >= _rotatingExpiresAt) return false;
            var clean = (token ?? "").Trim();
            return string.Equals(_currentRotatingToken, clean, StringComparison.OrdinalIgnoreCase)
                || (_currentRotatingToken.Length >= 6 && string.Equals(_currentRotatingToken[..6], clean, StringComparison.OrdinalIgnoreCase));
        }
    }
}
