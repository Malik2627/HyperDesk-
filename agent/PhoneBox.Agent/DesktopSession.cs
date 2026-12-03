using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// Attaches background worker threads to the active Windows interactive input desktop (WinSta0\Default)
/// so UI Automation, cursor movement, key injection, and clipboard access work even when launched from a service/shell.
/// </summary>
internal static class DesktopSession
{
#if WINDOWS
    private const uint GENERIC_ALL = 0x10000000;
    private const uint DESKTOP_ALL = 0x01FF;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    public static bool AttachCurrentThread()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var hDesk = OpenInputDesktop(0, false, DESKTOP_ALL);
        if (hDesk == IntPtr.Zero)
            hDesk = OpenInputDesktop(0, false, GENERIC_ALL);
        if (hDesk == IntPtr.Zero) return false;
        try
        {
            return SetThreadDesktop(hDesk);
        }
        finally
        {
            CloseDesktop(hDesk);
        }
    }
#else
    public static bool AttachCurrentThread() => false;
#endif
}
