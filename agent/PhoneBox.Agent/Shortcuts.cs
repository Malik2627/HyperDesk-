using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// Runs the shortcuts defined in config.json. The phone only sends a shortcut id, never a command.
/// A shortcut starts a program, presses keys, types text or runs a macro; toggles remember or read their on / off state.
/// </summary>
public static class Shortcuts
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Remembered = new();

    /// <returns>An error message, or null on success.</returns>
    public static string? Run(AgentConfig cfg, string id, ILogger log, PushStore? push = null, AudioControl? audio = null)
    {
        var sc = cfg.Shortcuts.FirstOrDefault(s => s.Id == id);
        if (sc is null) return $"no such shortcut: {id}";
        if (!sc.Toggle) return Execute(sc, log, cfg, 0, audio);
        var on = State(sc, push, audio) ?? false;
        var target = on && sc.OffCmd is not null ? new Shortcut { Label = sc.Label, Cmd = sc.OffCmd, Args = sc.OffArgs, Cwd = sc.Cwd } : sc;
        var err = Execute(target, log, cfg, 0, audio);
        if (err is null && sc.StateKey is null && sc.Cmd != "builtin:mute") Remembered[sc.Id] = !on;
        return err;
    }

    /// <summary>On / off state of the toggle keys, for the phone.</summary>
    public static Dictionary<string, bool>? States(AgentConfig cfg, PushStore push, AudioControl audio)
    {
        Dictionary<string, bool>? map = null;
        foreach (var sc in cfg.Shortcuts.Where(s => s.Toggle || s.Cmd == "builtin:mute"))
            if (State(sc, push, audio) is { } on) (map ??= [])[sc.Id] = on;
        return map;
    }

    public static bool? State(Shortcut sc, PushStore? push, AudioControl? audio)
    {
        if (sc.Cmd == "builtin:mute" && sc.StateKey is null) return audio?.Snapshot()?.Muted;
        if (sc.StateKey is not null)
        {
            if (push?.Snapshot().TryGetValue(sc.StateKey, out var item) != true) return false;
            var d = item!.Data;
            if (d.ValueKind == System.Text.Json.JsonValueKind.Object && d.TryGetProperty("value", out var v)) d = v;
            return d.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.Number => d.GetDouble() != 0,
                System.Text.Json.JsonValueKind.String => d.GetString() is { Length: > 0 } t && t.ToLowerInvariant() is not ("0" or "false" or "off" or "no"),
                _ => false,
            };
        }
        return Remembered.TryGetValue(sc.Id, out var r) && r;
    }

    /// <returns>An error message, or null on success.</returns>
    public static string? Execute(Shortcut sc, ILogger log, AgentConfig? cfg = null, int depth = 0, AudioControl? audio = null)
    {
        try
        {
            switch (sc.Cmd)
            {
                case "builtin:keys":
                    KeySender.SendKeys(sc.Args ?? "");
                    break;
                case "builtin:text":
                    KeySender.TypeText(sc.Args ?? "");
                    break;
                case "builtin:group":
                {
                    foreach (var appCmd in sc.Steps ?? [])
                    {
                        if (string.IsNullOrWhiteSpace(appCmd)) continue;
                        try
                        {
                            Launch(appCmd, null, sc.Cwd, log);
                        }
                        catch (Exception ex)
                        {
                            log.LogWarning("group launch step failed for {Cmd}: {Msg}", appCmd, ex.Message);
                        }
                        Thread.Sleep(80);
                    }
                    break;
                }
                case "builtin:macro":
                    if (depth > 3) throw new InvalidOperationException("macros call each other too deeply");
                    foreach (var step in sc.Steps ?? [])
                    {
                        var i = step.IndexOf(':');
                        var (kind, value) = i > 0 ? (step[..i].Trim().ToLowerInvariant(), step[(i + 1)..].Trim()) : ("keys", step.Trim());
                        switch (kind)
                        {
                            case "keys": KeySender.SendKeys(value); break;
                            case "text": KeySender.TypeText(value); break;
                            case "wait": Thread.Sleep(Math.Clamp(int.TryParse(value, out var ms) ? ms : 0, 0, 10_000)); break;
                            case "shortcut":
                                var other = cfg?.Shortcuts.FirstOrDefault(s => s.Id == value) ?? throw new InvalidOperationException($"no such shortcut: {value}");
                                if (Execute(other, log, cfg, depth + 1, audio) is { } err) throw new InvalidOperationException(err);
                                break;
                            default: throw new InvalidOperationException($"unknown macro step \"{step}\" (use keys:, text:, wait: or shortcut:)");
                        }
                        Thread.Sleep(40);
                    }
                    break;
#if WINDOWS
                case "builtin:lock":
                    LockWorkStation();
                    break;
                case "builtin:monitor-off":
                    // HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, 2 = off
                    PostMessage(0xFFFF, 0x0112, 0xF170, 2);
                    break;
                case "builtin:wake":
                    // HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, -1 = on
                    PostMessage(0xFFFF, 0x0112, 0xF170, -1);
                    mouse_event(0x0001, 0, 1, 0, 0);
                    mouse_event(0x0001, 0, -1, 0, 0);
                    keybd_event(0x10, 0, 0, 0);
                    keybd_event(0x10, 0, 2, 0);
                    SetThreadExecutionState(0x80000000 | 0x00000002 | 0x00000001);
                    break;
                case "builtin:mute":
                    try { (audio ?? new AudioControl()).ToggleMute(); } catch { }
                    Keys.Tap(Keys.VK_VOLUME_MUTE);
                    break;
#else
                case "builtin:lock":
                    if (OperatingSystem.IsMacOS()) Unix("pmset", "displaysleepnow");
                    else if (Sh.Run("loginctl", "lock-session") is null) Unix("xdg-screensaver", "lock");
                    break;
                case "builtin:monitor-off":
                    if (OperatingSystem.IsMacOS()) Unix("pmset", "displaysleepnow");
                    else Unix("xset", "dpms", "force", "off");
                    break;
                case "builtin:wake":
                    if (OperatingSystem.IsMacOS()) Unix("caffeinate", "-u", "-t", "2");
                    else Unix("xset", "dpms", "force", "on");
                    break;
                case "builtin:mute":
                    new AudioControl().ToggleMute();
                    break;
#endif
                default:
                    if (sc.Cmd.StartsWith("builtin:url ", StringComparison.OrdinalIgnoreCase))
                    {
                        var url = sc.Cmd["builtin:url ".Length..].Trim();
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                        break;
                    }
                    if (sc.Cmd.StartsWith("ctrl:", StringComparison.OrdinalIgnoreCase))
                    {
                        var act = sc.Cmd["ctrl:".Length..].ToLowerInvariant();
                        switch (act)
                        {
                            case "vol_up":
                                try { audio?.SetVolume(Math.Clamp((audio.Snapshot()?.Volume ?? 50) + 5, 0, 100)); } catch { }
#if WINDOWS
                                Keys.Tap(0xAF /* VK_VOLUME_UP */);
#endif
                                break;
                            case "vol_down":
                                try { audio?.SetVolume(Math.Clamp((audio.Snapshot()?.Volume ?? 50) - 5, 0, 100)); } catch { }
#if WINDOWS
                                Keys.Tap(0xAE /* VK_VOLUME_DOWN */);
#endif
                                break;
                            case "mute":
                                try { (audio ?? new AudioControl()).ToggleMute(); } catch { }
#if WINDOWS
                                Keys.Tap(Keys.VK_VOLUME_MUTE);
#endif
                                break;
                            case "vol_25":
                                try { audio?.SetVolume(25); } catch { }
                                break;
                            case "vol_50":
                                try { audio?.SetVolume(50); } catch { }
                                break;
                            case "vol_75":
                                try { audio?.SetVolume(75); } catch { }
                                break;
                            case "play_pause":
#if WINDOWS
                                Keys.Tap(Keys.VK_MEDIA_PLAY_PAUSE);
#endif
                                break;
                            case "next":
#if WINDOWS
                                Keys.Tap(0xB0 /* VK_MEDIA_NEXT_TRACK */);
#endif
                                break;
                            case "prev":
#if WINDOWS
                                Keys.Tap(0xB1 /* VK_MEDIA_PREV_TRACK */);
#endif
                                break;
                            case "stop":
#if WINDOWS
                                Keys.Tap(0xB2 /* VK_MEDIA_STOP */);
#endif
                                break;
                            case "bri_25":
                                new BrightnessControl().SetBrightness(25);
                                break;
                            case "bri_50":
                                new BrightnessControl().SetBrightness(50);
                                break;
                            case "bri_100":
                                new BrightnessControl().SetBrightness(100);
                                break;
                        }
                        break;
                    }
                    Launch(sc.Cmd, sc.Args, sc.Cwd, log);
                    break;
            }
            log.LogInformation("shortcut: {Label}", sc.Label);
            return null;
        }
        catch (Exception ex)
        {
            log.LogWarning("shortcut {Label} failed: {Msg}", sc.Label, ex.Message);
            return ex.Message;
        }
    }

    public static void Launch(string rawCmd, string? rawArgs, string? cwd, ILogger log)
    {
        var cmd = Home(rawCmd).Trim();
        var args = string.IsNullOrWhiteSpace(rawArgs) ? null : Home(rawArgs).Trim();

        // If shell:AppsFolder\ prefix is attached to a real filesystem path, strip it
        if (cmd.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
        {
            var target = cmd["shell:AppsFolder\\".Length..];
            if (target.Contains(":\\") || File.Exists(target))
            {
                cmd = target;
            }
        }

        // Handle Terminal
        if (cmd.Equals("wt.exe", StringComparison.OrdinalIgnoreCase) || cmd.Equals("wt", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var psiWt = new ProcessStartInfo("wt.exe") { UseShellExecute = true };
                if (args != null) psiWt.Arguments = args;
                Process.Start(psiWt);
                return;
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true });
                    return;
                }
                catch
                {
                    Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = true });
                    return;
                }
            }
        }

        // Handle Files / Explorer
        if (cmd.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || cmd.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (string.IsNullOrEmpty(args))
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                else
                    Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
                return;
            }
            catch { }
        }

        // Handle generic Browser
        if (cmd.Equals("browser", StringComparison.OrdinalIgnoreCase) || cmd.Equals("browser.exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://www.google.com") { UseShellExecute = true });
                return;
            }
            catch
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c start https://www.google.com") { CreateNoWindow = true, UseShellExecute = false });
                return;
            }
        }

        // Handle Task Manager
        if (cmd.Equals("taskmgr.exe", StringComparison.OrdinalIgnoreCase) || cmd.Equals("taskmgr", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
                return;
            }
            catch
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c start taskmgr.exe") { CreateNoWindow = true, UseShellExecute = false });
                return;
            }
        }

        // Handle shell:AppsFolder\...
        if (cmd.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase) || cmd.Contains("!"))
        {
            try
            {
                var psiShell = new ProcessStartInfo("explorer.exe", $"\"{cmd}\"") { UseShellExecute = true };
                Process.Start(psiShell);
                return;
            }
            catch
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c start \"\" \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false });
                return;
            }
        }

        // Standard execution with ShellExecute
        try
        {
            var psi = new ProcessStartInfo(cmd) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(args)) psi.Arguments = args;
            if (!string.IsNullOrEmpty(cwd)) psi.WorkingDirectory = Home(cwd);
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            log.LogWarning("Direct launch failed for {Cmd}, trying fallback cmd /c start: {Msg}", cmd, ex.Message);
            try
            {
                var fullCmd = string.IsNullOrEmpty(args) ? $"\"{cmd}\"" : $"\"{cmd}\" {args}";
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c start \"\" {fullCmd}") { CreateNoWindow = true, UseShellExecute = false });
            }
            catch (Exception ex2)
            {
                log.LogError(ex2, "Fallback launch failed for {Cmd}", cmd);
                throw;
            }
        }
    }

    /// <summary>"~" at the start of a path means the home folder (Linux / macOS style).</summary>
    private static string Home(string s) =>
        s == "~" || s.StartsWith("~/") ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + s[1..] : s.Replace(" ~/", " " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "/");

#if WINDOWS
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, nuint dwExtraInfo);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint esFlags);
#else
    private static void Unix(string tool, params string[] args)
    {
        if (Sh.Run(tool, args) is null && Sh.Which(tool) is null) throw new InvalidOperationException($"{tool} is not installed");
    }
#endif
}

#if WINDOWS
public static class Keys
{
    public const byte VK_VOLUME_MUTE = 0xAD;
    public const byte VK_MEDIA_PLAY_PAUSE = 0xB3;

    public static void Tap(byte vk)
    {
        keybd_event(vk, 0, 0, 0);
        keybd_event(vk, 0, 2 /* KEYEVENTF_KEYUP */, 0);
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
}
#endif
