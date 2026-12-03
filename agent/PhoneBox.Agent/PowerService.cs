using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

public sealed class UnlockPayload
{
    public string? Pin { get; set; }
}

public sealed class PowerService(ILogger<PowerService> log)
{
    public void Sleep()
    {
        if (OperatingSystem.IsWindows())
        {
            PostMessage(0xFFFF, 0x0112, 0xF170, 2); // monitor off
            PairingSecurityService.LogActivity("Power", "Turned display off / sleep");
        }
    }

    public void Wakeup()
    {
        if (OperatingSystem.IsWindows())
        {
            // Wake monitor and simulate activity
            PostMessage(0xFFFF, 0x0112, 0xF170, -1); // monitor on
            mouse_event(0x0001, 0, 1, 0, 0);
            mouse_event(0x0001, 0, -1, 0, 0);
            keybd_event(0x10, 0, 0, 0); // Shift down
            keybd_event(0x10, 0, 0x0002, 0); // Shift up
            keybd_event(0x0D, 0, 0, 0); // Enter down
            keybd_event(0x0D, 0, 0x0002, 0); // Enter up
            SetThreadExecutionState(0x80000000 | 0x00000002 | 0x00000001);
            PairingSecurityService.LogActivity("Power", "Woke display up");
        }
    }

    public void Unlock(string? pin)
    {
        if (!OperatingSystem.IsWindows()) return;

        // Wake screen
        Wakeup();
        Thread.Sleep(300);

        // Dismiss lock screen (Space bar)
        keybd_event(0x20, 0, 0, 0);
        keybd_event(0x20, 0, 0x0002, 0);
        Thread.Sleep(350);

        if (!string.IsNullOrEmpty(pin))
        {
            // Type PIN / Password and submit Enter
            KeySender.TypeText(pin);
            Thread.Sleep(100);
            keybd_event(0x0D, 0, 0, 0);
            keybd_event(0x0D, 0, 0x0002, 0);
            log.LogInformation("Submitted unlock credentials from phone biometric auth");
            PairingSecurityService.LogActivity("Security", "Unlocked PC via phone biometric authentication");
        }
        else
        {
            // Just hit Enter on prompt
            keybd_event(0x0D, 0, 0, 0);
            keybd_event(0x0D, 0, 0x0002, 0);
            PairingSecurityService.LogActivity("Security", "Dismissed lock screen via phone");
        }
    }

    public void Lock()
    {
        if (OperatingSystem.IsWindows())
        {
            LockWorkStation();
            PairingSecurityService.LogActivity("Power", "Locked workstation");
        }
    }

    public void Restart()
    {
        PairingSecurityService.LogActivity("Power", "Triggered PC Restart");
        Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
    }

    public void Shutdown()
    {
        PairingSecurityService.LogActivity("Power", "Triggered PC Shutdown");
        Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
    }

    public void Hibernate()
    {
        PairingSecurityService.LogActivity("Power", "Triggered PC Hibernate");
        Process.Start(new ProcessStartInfo("shutdown.exe", "/h") { CreateNoWindow = true, UseShellExecute = false });
    }

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, nuint dwExtraInfo);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint esFlags);
}
