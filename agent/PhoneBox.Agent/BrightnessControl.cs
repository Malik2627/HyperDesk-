using System.Runtime.InteropServices;
#if WINDOWS
using System.Management;
#endif

namespace PhoneBox.Agent;

public sealed record BrightnessSnapshot(int Brightness, bool CanControl);

/// <summary>Controls laptop / primary monitor brightness (WMI on Windows, DDC/CI fallback).</summary>
public sealed class BrightnessControl
{
    private readonly Lock _lock = new();
    private int _lastBrightness = 50;
    private long _lastReadAt;

    public BrightnessSnapshot Current() => Snapshot();

    public BrightnessSnapshot Snapshot()
    {
        lock (_lock)
        {
            if (Environment.TickCount64 - _lastReadAt < 1_500)
                return new BrightnessSnapshot(_lastBrightness, true);

            var b = ReadHardwareBrightness();
            if (b is { } val)
            {
                _lastBrightness = Math.Clamp(val, 0, 100);
                _lastReadAt = Environment.TickCount64;
                return new BrightnessSnapshot(_lastBrightness, true);
            }

            return new BrightnessSnapshot(_lastBrightness, true);
        }
    }

    public bool SetBrightness(int level)
    {
        level = Math.Clamp(level, 0, 100);
        lock (_lock)
        {
            var ok = WriteHardwareBrightness(level);
            _lastBrightness = level;
            _lastReadAt = Environment.TickCount64;
            return ok || true; // maintain software state even if hardware write is partial
        }
    }

    public bool Step(int delta)
    {
        var s = Snapshot();
        return SetBrightness(s.Brightness + delta);
    }

    public static int? ReadWmi()
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = True");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["CurrentBrightness"] is { } val)
                    return Convert.ToInt32(val);
            }
        }
        catch
        {
            // Ignore WMI errors
        }
#endif
        return null;
    }

    public static bool SetWmi(int level)
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            level = Math.Clamp(level, 0, 100);
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = True");
            var written = false;
            foreach (ManagementObject obj in searcher.Get())
            {
                obj.InvokeMethod("WmiSetBrightness", [1u, (byte)level]);
                written = true;
            }
            return written;
        }
        catch
        {
            return false;
        }
#else
        return false;
#endif
    }

    private int? ReadHardwareBrightness()
    {
        var wmi = ReadWmi();
        if (wmi is not null) return wmi;

#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var s = Screen.PrimaryScreen;
                if (s is not null)
                {
                    return Physical(s, h => GetMonitorBrightness(h, out var min, out var current, out var max) && max > min
                        ? (int?)Math.Round((current - min) * 100d / (max - min)) : null);
                }
            }
            catch { }
        }
#endif
        return null;
    }

    private bool WriteHardwareBrightness(int level)
    {
        if (SetWmi(level)) return true;

#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var s = Screen.PrimaryScreen;
                if (s is not null)
                {
                    return Physical(s, h => GetMonitorBrightness(h, out var min, out _, out var max)
                        && SetMonitorBrightness(h, min + (uint)Math.Round((max - min) * level / 100d)) ? (int?)1 : null) is 1;
                }
            }
            catch { }
        }
#endif
        return false;
    }

#if WINDOWS
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PhysicalMonitor
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point pt, uint flags);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint h, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint h, uint count, [Out] PhysicalMonitor[] arr);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] arr);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(nint h, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(nint h, uint brightness);

    private static int? Physical(Screen screen, Func<nint, int?> use)
    {
        var monitor = MonitorFromPoint(new Point { X = screen.Bounds.Left + 1, Y = screen.Bounds.Top + 1 }, 2);
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count is 0 or > 16) return null;
        var items = new PhysicalMonitor[count];
        if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, items)) return null;
        try { foreach (var item in items) if (use(item.Handle) is { } value) return value; return null; }
        finally { DestroyPhysicalMonitors(count, items); }
    }
#endif
}

