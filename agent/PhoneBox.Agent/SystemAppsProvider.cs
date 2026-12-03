using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed record SystemAppItem(string Name, string AppId, string Cmd, string Icon, string? IconData = null);

public sealed class SystemAppsProvider(ILogger<SystemAppsProvider> log)
{
    private readonly Lock _lock = new();
    private List<SystemAppItem>? _cached;
    private long _lastFetch;

    public IReadOnlyList<SystemAppItem> GetApps(bool force = false)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!force && _cached is { Count: > 0 } && now - _lastFetch < 300_000)
                return _cached;

            var apps = FetchApps();
            if (apps.Count > 0 || _cached is null)
            {
                _cached = apps;
                _lastFetch = now;
            }
            return _cached ?? [];
        }
    }

    private List<SystemAppItem> FetchApps()
    {
        var list = new List<SystemAppItem>();
        if (!OperatingSystem.IsWindows()) return list;

        try
        {
            // Map Start Menu shortcuts (.lnk files) to extract their real icons and target commands
            var startMenuLnk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var startDirs = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs")
            };

            foreach (var dir in startDirs)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (var file in Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories))
                    {
                        var fn = Path.GetFileNameWithoutExtension(file);
                        if (!string.IsNullOrWhiteSpace(fn))
                            startMenuLnk.TryAdd(fn, file);
                    }
                }
                catch { }
            }

            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add("[Console]::OutputEncoding=[Text.Encoding]::UTF8; Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress");

            using var p = Process.Start(psi);
            if (p is null) return list;

            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(8000);

            if (string.IsNullOrWhiteSpace(output)) return list;

            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (!el.TryGetProperty("Name", out var nameProp) || !el.TryGetProperty("AppID", out var appIdProp))
                    continue;

                var name = nameProp.GetString()?.Trim() ?? "";
                var appId = appIdProp.GetString()?.Trim() ?? "";

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId))
                    continue;

                // Filter out non-user-facing programs: uninstallers, documentation, troubleshooters, tools
                if (appId.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) ||
                    appId.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                    appId.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Help", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Documentation", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Readme", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Troubleshoot", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Diagnostics", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Release Notes", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("{", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!seenNames.Add(name)) continue;

                // Determine executable / shortcut command
                string cmd;
                if (appId.Contains(":\\") || File.Exists(appId))
                {
                    cmd = appId;
                }
                else if (startMenuLnk.TryGetValue(name, out var lnkPath))
                {
                    cmd = lnkPath;
                }
                else
                {
                    cmd = "shell:AppsFolder\\" + appId;
                }

                // Extract real high-resolution application icon
                string? iconData = null;
                if (startMenuLnk.TryGetValue(name, out var lnkFile) && File.Exists(lnkFile))
                {
                    iconData = TryExtractIcon(lnkFile);
                }
                if (iconData is null && File.Exists(appId))
                {
                    iconData = TryExtractIcon(appId);
                }
                if (iconData is null)
                {
                    iconData = TryExtractUwpIcon(appId);
                }

                var fallbackIcon = PickIcon(name, appId);
                list.Add(new SystemAppItem(name, appId, cmd, fallbackIcon, iconData));
            }

            // Also check if any prominent Start Menu apps were missed by Get-StartApps
            foreach (var kv in startMenuLnk)
            {
                var name = kv.Key;
                var lnk = kv.Value;

                if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Help", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Documentation", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Readme", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (seenNames.Add(name))
                {
                    var iconData = TryExtractIcon(lnk);
                    list.Add(new SystemAppItem(name, name, lnk, PickIcon(name, ""), iconData));
                }
            }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Failed to fetch StartApps");
        }

        return list;
    }

    private static string? TryExtractIcon(string path)
    {
#if WINDOWS
        try
        {
            if (!File.Exists(path)) return null;
            using var ico = Icon.ExtractAssociatedIcon(path);
            if (ico is null) return null;
            using var bmp = ico.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            return null;
        }
#else
        return null;
#endif
    }

    private static string? TryExtractUwpIcon(string appId)
    {
        try
        {
            // Look for package logo in WindowsApps
            var idx = appId.IndexOf('!');
            var pkgName = idx > 0 ? appId[..idx] : appId;
            var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            if (!Directory.Exists(localApp)) return null;

            var match = Directory.GetDirectories(localApp, pkgName + "*").FirstOrDefault();
            if (match is null) return null;

            // Search for assets logo PNG
            var pngs = Directory.GetFiles(match, "*logo*.png", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(match, "*applist*.png", SearchOption.AllDirectories))
                .Concat(Directory.GetFiles(match, "*square*.png", SearchOption.AllDirectories))
                .Where(f => !f.Contains("contrast-black", StringComparison.OrdinalIgnoreCase) && !f.Contains("contrast-white", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();

            if (pngs is not null && File.Exists(pngs))
            {
                var bytes = File.ReadAllBytes(pngs);
                return "data:image/png;base64," + Convert.ToBase64String(bytes);
            }
        }
        catch { }

        return null;
    }

    private static string PickIcon(string name, string appId)
    {
        var n = name.ToLowerInvariant();
        var a = appId.ToLowerInvariant();

        if (n.Contains("calc") || a.Contains("calc")) return "🧮";
        if (n.Contains("chrome") || n.Contains("edge") || n.Contains("brave") || n.Contains("firefox") || n.Contains("browser") || a.Contains("browser")) return "🌐";
        if (n.Contains("terminal") || n.Contains("powershell") || n.Contains("prompt") || n.Contains("cmd") || n.Contains("bash")) return "⌨️";
        if (n.Contains("studio") || n.Contains("code") || n.Contains("antigravity") || n.Contains("developer") || n.Contains("ide")) return "💻";
        if (n.Contains("spotify") || n.Contains("music") || n.Contains("audio") || n.Contains("player") || a.Contains("spotify")) return "🎵";
        if (n.Contains("store") || a.Contains("winstore")) return "🛍️";
        if (n.Contains("setting") || n.Contains("control panel") || a.Contains("settings")) return "⚙️";
        if (n.Contains("snip") || n.Contains("screen") || n.Contains("clip")) return "✂️";
        if (n.Contains("file") || n.Contains("explorer") || a.Contains("explorer")) return "📁";
        if (n.Contains("paint") || n.Contains("photo") || n.Contains("draw") || n.Contains("image")) return "🎨";
        if (n.Contains("word") || n.Contains("doc")) return "📝";
        if (n.Contains("excel") || n.Contains("sheet") || n.Contains("table")) return "📊";
        if (n.Contains("powerpoint") || n.Contains("presentation") || n.Contains("slide")) return "📽️";
        if (n.Contains("mail") || n.Contains("outlook")) return "✉️";
        if (n.Contains("game") || n.Contains("xbox") || n.Contains("steam")) return "🎮";
        if (n.Contains("camera")) return "📷";
        if (n.Contains("weather")) return "🌤️";
        if (n.Contains("map") || n.Contains("earth")) return "🗺️";
        if (n.Contains("link") || n.Contains("phone")) return "📱";

        return "💻";
    }
}
