using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

public sealed record WindowItem(long Handle, string Title);
public sealed record OpenAppItem(string Name, string Title, int WindowCount, bool HasIcon, IReadOnlyList<WindowItem> Windows, bool IsActive = false);
public sealed record WindowActivateRequest(long? Handle);

/// <summary>
/// Discovers currently running desktop application windows and activates them on demand.
/// </summary>
public sealed class WindowManager(ProcessMonitor procs, ILogger<WindowManager> log)
{
    private string? _lastActivatedName;
    private nint _lastActivatedHwnd;
    private long _lastActivatedAt;

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm", "PhoneBoxAgent", "HyperDesk", "sihost", "taskhostw", "SearchHost", "ShellExperienceHost",
        "TextInputHost", "LockApp", "SystemSettingsBroker", "RuntimeBroker",
        "conhost", "cmd", "powershell", "audiodg"
    };

    public IReadOnlyList<OpenAppItem> GetOpenApps()
    {
        if (!OperatingSystem.IsWindows()) return [];
        int totalSeen = 0, visibleCount = 0, textCount = 0, passedExStyle = 0, uncloakedCount = 0, sizeCount = 0, acceptedCount = 0;
        string? firstAcceptedProcName = null;
        try
        {
            var windowsByProc = new Dictionary<string, (string Title, List<WindowItem> Windows, HashSet<uint> Pids)>(StringComparer.OrdinalIgnoreCase);

            bool Proc(nint hWnd, nint _)
            {
                totalSeen++;
                try
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    visibleCount++;

                    var len = GetWindowTextLength(hWnd);
                    if (len <= 0) return true;
                    textCount++;

                    var exStyle = GetWindowLong(hWnd, -20 /*GWL_EXSTYLE*/);
                    if ((exStyle & 0x00000080 /*WS_EX_TOOLWINDOW*/) != 0) return true;
                    passedExStyle++;

                    if (DwmGetWindowAttribute(hWnd, 14 /*DWMWA_CLOAKED*/, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                        return true;
                    uncloakedCount++;

                    if (!GetWindowRect(hWnd, out var rect) || rect.Right - rect.Left <= 10 || rect.Bottom - rect.Top <= 10)
                        return true;
                    sizeCount++;

                    var sb = new StringBuilder(len + 1);
                    GetWindowText(hWnd, sb, sb.Capacity);
                    var title = sb.ToString().Trim();
                    if (string.IsNullOrEmpty(title) || title == "Program Manager") return true;

                    GetWindowThreadProcessId(hWnd, out var pid);
                    if (pid == 0 || pid == Environment.ProcessId) return true;

                    using var p = Process.GetProcessById((int)pid);
                    var name = p.ProcessName;

                    if (string.Equals(name, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                    {
                        uint childPid = 0;
                        EnumChildWindows(hWnd, (hChild, _) =>
                        {
                            GetWindowThreadProcessId(hChild, out var cPid);
                            if (cPid != 0 && cPid != pid)
                            {
                                childPid = cPid;
                                return false;
                            }
                            return true;
                        }, nint.Zero);

                        if (childPid != 0)
                        {
                            try
                            {
                                using var cp = Process.GetProcessById((int)childPid);
                                name = cp.ProcessName;
                                pid = childPid;
                            }
                            catch { }
                        }
                        else
                        {
                            name = title;
                        }
                    }

                    if (IgnoredProcesses.Contains(name)) return true;

                    acceptedCount++;
                    firstAcceptedProcName ??= name;

                    // Group by app process name
                    if (!windowsByProc.TryGetValue(name, out var entry))
                    {
                        procs.EnsureMeta((int)pid, name);
                        var procDetail = procs.Detail(name);
                        var friendlyTitle = !string.IsNullOrWhiteSpace(procDetail.Title) 
                            && !procDetail.Title.Equals(name, StringComparison.OrdinalIgnoreCase)
                            && !procDetail.Title.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            ? procDetail.Title
                            : !string.IsNullOrWhiteSpace(title) ? title : name;
                        if (friendlyTitle.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            friendlyTitle = friendlyTitle[..^4];
                        entry = (friendlyTitle, new List<WindowItem>(), new HashSet<uint>());
                        windowsByProc[name] = entry;
                    }

                    entry.Pids.Add(pid);
                    entry.Windows.Add(new WindowItem(hWnd.ToInt64(), title));
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Window filter error on hWnd {Hwnd}", hWnd);
                }
                return true;
            }

            var hDesk = OpenInputDesktop(0, false, 0x0001 /*DESKTOP_READOBJECTS*/ | 0x0040 /*DESKTOP_ENUMERATE*/);
            if (hDesk != 0)
            {
                try { EnumDesktopWindows(hDesk, Proc, nint.Zero); }
                finally { CloseDesktop(hDesk); }
            }
            else
            {
                EnumWindows(Proc, nint.Zero);
            }

            log.LogDebug("GetOpenApps stats (hDesk={HDesk}): total={Total}, visible={Vis}, text={Text}, exStyle={Ex}, uncloaked={Unc}, size={Size}, accepted={Acc}, apps={Apps}",
                hDesk, totalSeen, visibleCount, textCount, passedExStyle, uncloakedCount, sizeCount, acceptedCount, windowsByProc.Count);

            var fgHwnd = GetForegroundWindow();
            uint fgPid = 0;
            string? fgProcName = null;
            if (fgHwnd != nint.Zero)
            {
                GetWindowThreadProcessId(fgHwnd, out fgPid);
                try
                {
                    using var p = Process.GetProcessById((int)fgPid);
                    fgProcName = p.ProcessName;
                }
                catch { }
            }

            // Check if fgProcName is one of our open apps
            bool fgBelongsToOpenApps = fgHwnd != nint.Zero && windowsByProc.Any(kv =>
                kv.Value.Windows.Any(w => (nint)w.Handle == fgHwnd)
                || (fgPid != 0 && kv.Value.Pids.Contains(fgPid))
                || (!string.IsNullOrEmpty(fgProcName) && string.Equals(fgProcName, kv.Key, StringComparison.OrdinalIgnoreCase))
            );

            // Determine which app should be marked active:
            // Prefer the actual foreground app if it's one of the open apps.
            // If foreground window is non-app (e.g. system UI or phone interaction), check last activated.
            string? activeTargetName = null;
            if (fgBelongsToOpenApps)
            {
                activeTargetName = fgProcName;
            }
            else if (!string.IsNullOrEmpty(_lastActivatedName)
                && Environment.TickCount64 - _lastActivatedAt < 120_000
                && windowsByProc.ContainsKey(_lastActivatedName))
            {
                activeTargetName = _lastActivatedName;
            }

            var items = windowsByProc.Select(kv =>
            {
                var isActive = false;
                if (activeTargetName != null)
                {
                    isActive = string.Equals(kv.Key, activeTargetName, StringComparison.OrdinalIgnoreCase);
                }
                else if (fgHwnd != nint.Zero)
                {
                    isActive = kv.Value.Windows.Any(w => (nint)w.Handle == fgHwnd)
                        || (fgPid != 0 && kv.Value.Pids.Contains(fgPid))
                        || (!string.IsNullOrEmpty(fgProcName) && string.Equals(fgProcName, kv.Key, StringComparison.OrdinalIgnoreCase));
                }
                return new OpenAppItem(
                    kv.Key,
                    kv.Value.Title,
                    kv.Value.Windows.Count,
                    procs.Icon(kv.Key) is not null,
                    kv.Value.Windows,
                    isActive
                );
            }).ToList();

            return items.OrderByDescending(a => a.IsActive).ThenByDescending(a => a.WindowCount).ThenBy(a => a.Title).ToList();
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Window enumeration failed");
            return [];
        }
    }

    public bool Activate(long handle)
    {
        if (!OperatingSystem.IsWindows() || handle == 0) return false;
        try
        {
            var hWnd = (nint)handle;
            _lastActivatedHwnd = hWnd;
            _lastActivatedAt = Environment.TickCount64;
            try
            {
                GetWindowThreadProcessId(hWnd, out var actPid);
                if (actPid != 0)
                {
                    using var p = Process.GetProcessById((int)actPid);
                    _lastActivatedName = p.ProcessName;
                }
            }
            catch { }

            if (IsIconic(hWnd)) ShowWindow(hWnd, 9 /*SW_RESTORE*/);
            else ShowWindow(hWnd, 5 /*SW_SHOW*/);

            // Force window to top by toggling HWND_TOPMOST then HWND_NOTOPMOST
            SetWindowPos(hWnd, (nint)(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x0001 /*SWP_NOSIZE*/ | 0x0002 /*SWP_NOMOVE*/ | 0x0040 /*SWP_SHOWWINDOW*/);
            SetWindowPos(hWnd, (nint)(-2) /*HWND_NOTOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040);

            keybd_event(0, 0, 0, 0);
            SetForegroundWindow(hWnd);
            BringWindowToTop(hWnd);
            return true;
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Window activation failed for {Handle}", handle);
            return false;
        }
    }

    public bool ActivateApp(string name)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(name)) return false;
        _lastActivatedName = name;
        _lastActivatedAt = Environment.TickCount64;
        var apps = GetOpenApps();
        var app = apps.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (app is null || app.Windows.Count == 0) return false;
        return Activate(app.Windows[0].Handle);
    }

    public bool Close(long handle, string? name = null)
    {
        if (!OperatingSystem.IsWindows()) return false;
        bool closed = false;
        try
        {
            if (handle != 0)
            {
                PostMessage((nint)handle, 0x0010 /*WM_CLOSE*/, 0, 0);
                closed = true;
            }
            if (!string.IsNullOrWhiteSpace(name))
            {
                var apps = GetOpenApps();
                var app = apps.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
                if (app is not null)
                {
                    foreach (var w in app.Windows)
                    {
                        PostMessage((nint)w.Handle, 0x0010 /*WM_CLOSE*/, 0, 0);
                        closed = true;
                    }
                }
                var killRes = procs.Kill(name);
                if (killRes.Killed > 0) closed = true;
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Failed to close window/app {Handle} {Name}", handle, name);
        }
        return closed;
    }

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint hWnd, EnumWindowsProc lpfn, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumDesktopWindows(nint hDesktop, EnumWindowsProc lpfn, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseDesktop(nint hDesktop);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hWnd);
    [DllImport("user32.dll")] private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(nint hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(nint hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hWnd);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
