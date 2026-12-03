using System.Diagnostics;

namespace PhoneBox.Agent;

/// <summary>
/// While a phone is connected over USB, keeps an "adb reverse tcp:8765 tcp:8765" rule in place so that
/// 127.0.0.1:8765 on the phone reaches this agent. When a phone is newly plugged in, wakes it and opens the panel.
/// </summary>
public sealed class AdbReverse(ConfigStore cfg, ILogger<AdbReverse> log, AgentEndpoint? endpoint = null) : BackgroundService
{
    public const string PanelActivity = "com.phynex.hyperdesk/.MainActivity";
    public const string FallbackActivity = "net.oxog.phonebox.deskpanel/.MainActivity";
    private const string HomeAlias = "com.phynex.hyperdesk/.HomeAlias";

    private async Task<string> ResolveActivityAsync(string adb, string device, CancellationToken ct)
    {
        var hasHyperdesk = (await Adb(adb, $"-s \"{device}\" shell pm path com.phynex.hyperdesk", ct, anyExit: true)).Contains("package:");
        if (hasHyperdesk) return PanelActivity;
        var hasHyperdeckOld = (await Adb(adb, $"-s \"{device}\" shell pm path com.phynex.hyperdeck", ct, anyExit: true)).Contains("package:");
        if (hasHyperdeckOld) return "com.phynex.hyperdeck/.MainActivity";
        return FallbackActivity;
    }
    private readonly HashSet<string> _homeSet = [];
    private readonly HashSet<string> _awakeSet = [];
    private volatile string[] _missingApp = [];

    /// <summary>Connected phones that do not have the HyperDesk app yet (installed from Settings).</summary>
    public string[] MissingApp => _missingApp;
    private const string Rule = "tcp:8765";
    private string TargetRule => $"tcp:{endpoint?.Port ?? 8765}";

    private string _lastState = "";
    private volatile string[] _devices = [];
    private volatile string[] _all = [];

    public bool Connected => PairingSecurityService.HasPairedDevice() && ApprovalStore.UsbPhoneConnected && _devices.Length > 0;
    /// <summary>Why the phone is missing from adb although it reports in over Wi-Fi (see <see cref="UsbDoctor"/>), or null.</summary>
    public string? UsbProblem => UsbDoctor.Diagnose(ChargeGuard.LastReport, Connected, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private string? _lastProblem;
    public string Devices => string.Join(", ", _devices);
    /// <summary>All attached devices, before the deviceSerial filter (for the settings page).</summary>
    public string[] AllDevices => _all;
    public event Action? StateChanged;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Ensure(ct); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Report($"adb error: {ex.Message}"); }
            await Task.Delay(TimeSpan.FromSeconds(4), ct);
        }
    }

    public async Task OpenPanelAsync()
    {
        var adb = FindAdb(cfg.Get().AdbPath);
        if (adb is null) return;
        foreach (var d in _devices)
        {
            var act = await ResolveActivityAsync(adb, d, CancellationToken.None);
            await Adb(adb, $"-s \"{d}\" shell input keyevent KEYCODE_WAKEUP", CancellationToken.None);
            await Adb(adb, $"-s \"{d}\" shell am start -n {act}", CancellationToken.None);
        }
    }

    private ScreenSynchronizer? _screenSync;
    private ScreenSynchronizer ScreenSync => LazyInitializer.EnsureInitialized(ref _screenSync,
        () => new ScreenSynchronizer(MacSessionLock.IsLocked, ApplyScreenAsync));

    public Task<bool> SyncSessionAsync(CancellationToken ct, bool force = false) => ScreenSync.ReconcileAsync(_devices, ct, force);
    public Task ResetSessionAsync(CancellationToken ct) => ScreenSync.ResetAsync(ct);

    private async Task ApplyScreenAsync(string device, bool locked, CancellationToken ct)
    {
        var adb = FindAdb(cfg.Get().AdbPath);
        if (adb is null) throw new IOException("ADB is not available");
        if (locked) await Adb(adb, $"-s \"{device}\" shell input keyevent KEYCODE_SLEEP", ct);
        else
        {
            var act = await ResolveActivityAsync(adb, device, ct);
            await Adb(adb, $"-s \"{device}\" shell input keyevent KEYCODE_WAKEUP", ct);
            // A secure PIN/password keyguard still needs the user's unlock.
            await Adb(adb, $"-s \"{device}\" shell wm dismiss-keyguard", ct);
            await Adb(adb, $"-s \"{device}\" shell am start -n {act}", ct);
        }
        log.LogInformation("{Device}: phone screen {State}", device, locked ? "asleep" : "awake");
    }

    private async Task Ensure(CancellationToken ct)
    {
        var adb = FindAdb(cfg.Get().AdbPath);
        if (adb is null)
        {
            SetDevices([]);
            Report("adb not found: " + (OperatingSystem.IsWindows() ? "run 'winget install Google.PlatformTools'"
                : OperatingSystem.IsMacOS() ? "run 'brew install android-platform-tools'" : "run 'sudo apt install adb' (or your distribution's package)") + " or set adbPath in the settings");
            return;
        }

        var serial = cfg.Get().DeviceSerial;
        var rawDevices = (await Adb(adb, "devices", ct))
            .Split('\n').Skip(1)
            .Select(l => l.Trim().Split('\t'))
            .Where(p => p.Length == 2 && p[1] == "device")
            .Select(p => p[0])
            .ToArray();
        // If multiple devices share the same root identifier (e.g. mDNS duplicate with ' (2).'), keep the primary one
        var devices = rawDevices
            .GroupBy(d => d.Replace(" (2)", "").Replace(" (3)", ""))
            .Select(g => g.First())
            .ToArray();
        // Only allow the paired device over ADB (USB or wireless debugging); ignore all other attached phones.
        var paired = PairingSecurityService.GetPairedDevice();
        if (paired is null)
        {
            _all = [];
            SetDevices([]);
            _missingApp = [];
            Report("waiting for QR pairing (ignoring unpaired USB/wireless debugging devices)");
            return;
        }

        var matched = new List<string>();
        foreach (var d in devices)
        {
            if (!string.IsNullOrEmpty(serial) && d != serial) continue;
            var hwSerial = (await Adb(adb, $"-s \"{d}\" shell getprop ro.serialno", ct, anyExit: true)).Trim();
            if (!string.IsNullOrEmpty(paired.AdbSerial))
            {
                if (string.Equals(hwSerial, paired.AdbSerial, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(d, paired.AdbSerial, StringComparison.OrdinalIgnoreCase))
                {
                    matched.Add(d);
                }
                continue;
            }
            var mfg = (await Adb(adb, $"-s \"{d}\" shell getprop ro.product.manufacturer", ct, anyExit: true)).Trim();
            var mdl = (await Adb(adb, $"-s \"{d}\" shell getprop ro.product.model", ct, anyExit: true)).Trim();
            var combined = $"{mfg} {mdl}".Trim();
            if (string.IsNullOrEmpty(paired.Model)
                || string.Equals(combined, paired.Model, StringComparison.OrdinalIgnoreCase)
                || paired.Model.Contains(mdl, StringComparison.OrdinalIgnoreCase))
            {
                matched.Add(d);
                if (!string.IsNullOrEmpty(hwSerial) && ApprovalStore.UsbPhoneConnected)
                    PairingSecurityService.SetAdbSerial(paired.DeviceId, hwSerial);
            }
        }
        devices = [.. matched];
        _all = devices;

        SetDevices(devices);
        var problem = UsbProblem;
        if (problem != _lastProblem)
        {
            _lastProblem = problem;
            if (problem is not null) log.LogWarning("USB: {Problem}", problem);
            if (problem is null && devices.Length > 0) log.LogInformation("USB: the phone is back on USB");
        }
        if (devices.Length == 0) { Report("no phone connected, waiting..."); return; }

        _missingApp = _missingApp.Where(devices.Contains).ToArray();
        foreach (var d in devices)
        {
            var list = await Adb(adb, $"-s \"{d}\" reverse --list", ct);
            if (list.Contains(Rule) && !_missingApp.Contains(d)) continue;
            // is the app there at all? (check HyperDesk first, then legacy packages)
            var hasHyperdesk = (await Adb(adb, $"-s \"{d}\" shell pm path com.phynex.hyperdesk", ct, anyExit: true)).Contains("package:");
            var hasHyperdeckOld = !hasHyperdesk && (await Adb(adb, $"-s \"{d}\" shell pm path com.phynex.hyperdeck", ct, anyExit: true)).Contains("package:");
            var hasLegacy = !hasHyperdesk && !hasHyperdeckOld && (await Adb(adb, $"-s \"{d}\" shell pm path net.oxog.phonebox.deskpanel", ct, anyExit: true)).Contains("package:");
            var installed = hasHyperdesk || hasHyperdeckOld || hasLegacy;
            var act = hasHyperdesk ? PanelActivity : (hasHyperdeckOld ? "com.phynex.hyperdeck/.MainActivity" : FallbackActivity);
            _missingApp = installed ? _missingApp.Where(x => x != d).ToArray() : _missingApp.Union([d]).ToArray();
            if (!installed) { Report($"{d}: the HyperDesk app is not installed (Settings › General › Install the phone app)"); continue; }
            if (list.Contains(Rule)) continue;
            await Adb(adb, $"-s \"{d}\" reverse {Rule} {TargetRule}", ct);
            log.LogInformation("{Device}: adb reverse port forwarding ready (background connection)", d);
        }
        // Settings › Display › home screen: the app offers itself as a home app; make it the default one (no root needed).
        if (cfg.Get().Display.HomeScreen)
        {
            foreach (var d in devices.Where(d => !_homeSet.Contains(d)))
            {
                var r = await Adb(adb, $"-s \"{d}\" shell cmd package set-home-activity {HomeAlias}", ct);
                if (!r.Contains("Success")) continue; // the app has not enabled its home entry yet; try again shortly
                _homeSet.Add(d);
                log.LogInformation("{Device}: HyperDesk is now the home app", d);
            }
        }
        else _homeSet.Clear();
        // Settings › Display › keep awake: Android's screen saver (Daydream) starts on the dock or charger and covers the
        // panel; turn it off and keep the screen on while plugged in (plain adb settings, no root).
        if (cfg.Get().Display.KeepAwake)
        {
            foreach (var d in devices.Where(d => !_awakeSet.Contains(d) && !_missingApp.Contains(d)))
            {
                await Adb(adb, $"-s \"{d}\" shell settings put secure screensaver_enabled 0", ct);
                await Adb(adb, $"-s \"{d}\" shell settings put secure screensaver_activate_on_dock 0", ct);
                await Adb(adb, $"-s \"{d}\" shell settings put secure screensaver_activate_on_sleep 0", ct);
                await Adb(adb, $"-s \"{d}\" shell settings put global stay_on_while_plugged_in 7", ct);
                _awakeSet.Add(d);
                log.LogInformation("{Device}: screen saver off, stays awake while plugged in", d);
            }
        }
        else _awakeSet.Clear();
        _awakeSet.IntersectWith(devices);
        Report($"phone connected: {Devices}");
    }

    private void SetDevices(string[] devices)
    {
        var changed = string.Join(",", devices) != string.Join(",", _devices);
        _devices = devices;
        if (changed) StateChanged?.Invoke();
    }

    private void Report(string state)
    {
        if (state == _lastState) return;
        _lastState = state;
        log.LogInformation("{State}", state);
    }

    public static string? FindAdb(string? configured)
    {
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
        var candidates = new List<string>();
        if (!OperatingSystem.IsWindows())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
                candidates.Add(Path.Combine(dir, "adb"));
            candidates.AddRange([Path.Combine(home, "Android", "Sdk", "platform-tools", "adb"), Path.Combine(home, "Library", "Android", "sdk", "platform-tools", "adb"),
                "/opt/homebrew/bin/adb", "/usr/local/bin/adb", "/usr/bin/adb", "/usr/lib/android-sdk/platform-tools/adb"]);
            return candidates.FirstOrDefault(File.Exists);
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            candidates.Add(Path.Combine(dir.Trim(), "adb.exe"));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Android", "Sdk", "platform-tools", "adb.exe"));
        var winget = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(winget))
            candidates.AddRange(Directory.GetDirectories(winget, "Google.PlatformTools*")
                .Select(d => Path.Combine(d, "platform-tools", "adb.exe")));
        return candidates.FirstOrDefault(File.Exists);
    }

    internal static async Task<string> Adb(string adb, string args, CancellationToken ct, bool anyExit = false)
    {
        var psi = new ProcessStartInfo(adb, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = AppPaths.NeutralCwd,
        };
        var result = await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(8), ct);
        if (result.ExitCode != 0 && !anyExit) throw new IOException($"ADB exited with code {result.ExitCode}");
        return result.Output;
    }
}
