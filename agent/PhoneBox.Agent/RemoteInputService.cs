using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

public sealed class MouseInputPayload
{
    [JsonPropertyName("action")] public string Action { get; set; } = "move"; // move, down, up, click, rclick, scroll, zoom
    [JsonPropertyName("click")] public string? Click { get; set; } // left, right
    [JsonPropertyName("dx")] public float Dx { get; set; }
    [JsonPropertyName("dy")] public float Dy { get; set; }
    [JsonPropertyName("button")] public string? Button { get; set; } // left, right, middle
    [JsonPropertyName("speed")] public float Speed { get; set; } = 1.0f; // DPI multiplier (0.5x to 3.0x)
    [JsonPropertyName("dragToggle")] public bool? DragToggle { get; set; }
    [JsonPropertyName("zoomDelta")] public float? ZoomDelta { get; set; }
}

public sealed class KeyInputPayload
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("modifiers")] public List<string>? Modifiers { get; set; }
}

public sealed class TextInputPayload
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class RemoteInputService
{
    private readonly ILogger<RemoteInputService> _log;
    private readonly BlockingCollection<Action> _queue = new(512);
    private float _remX;
    private float _remY;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public RemoteInputService(ILogger<RemoteInputService> log)
    {
        _log = log;
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            var t = new Thread(InputWorkerLoop)
            {
                IsBackground = true,
                Name = "HyperDeskInputWorker"
            };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
#endif
    }

    private void InputWorkerLoop()
    {
        DesktopSession.AttachCurrentThread();
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                _log.LogDebug("input worker: {Msg}", ex.Message);
            }
        }
    }

    private void Enqueue(Action work)
    {
        if (!OperatingSystem.IsWindows()) return;
        _queue.TryAdd(work);
    }

    public void HandleMouse(MouseInputPayload input)
    {
        if (!OperatingSystem.IsWindows()) return;
        Enqueue(() => HandleMouseOnDesktop(input));
    }

    private void HandleMouseOnDesktop(MouseInputPayload input)
    {
        if (!string.IsNullOrEmpty(input.Click))
        {
            input.Action = input.Click.Equals("right", StringComparison.OrdinalIgnoreCase) ? "rclick" : "click";
        }
        if (input.DragToggle.HasValue)
        {
            input.Action = input.DragToggle.Value ? "down" : "up";
            input.Button = "left";
        }
        if (input.ZoomDelta.HasValue && Math.Abs(input.ZoomDelta.Value) > 0.01f)
        {
            input.Action = "zoom";
            input.Dy = input.ZoomDelta.Value;
        }

        var factor = Math.Clamp(input.Speed, 0.2f, 5.0f);

        switch (input.Action.ToLowerInvariant())
        {
            case "move":
                _remX += input.Dx * factor;
                _remY += input.Dy * factor;
                var moveX = (int)Math.Truncate(_remX);
                var moveY = (int)Math.Truncate(_remY);
                _remX -= moveX;
                _remY -= moveY;
                if (moveX != 0 || moveY != 0)
                {
                    if (!GetCursorPos(out var pt))
                    {
                        DesktopSession.AttachCurrentThread();
                        GetCursorPos(out pt);
                    }
                    if (!SetCursorPos(pt.X + moveX, pt.Y + moveY))
                    {
                        mouse_event(MOUSEEVENTF_MOVE, moveX, moveY, 0, 0);
                    }
                }
                break;

            case "click":
                mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
                Thread.Sleep(15);
                mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
                break;

            case "rclick":
                mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0);
                Thread.Sleep(15);
                mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0);
                break;

            case "down":
                if (input.Button?.Equals("right", StringComparison.OrdinalIgnoreCase) == true)
                    mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, 0);
                else
                    mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
                break;

            case "up":
                if (input.Button?.Equals("right", StringComparison.OrdinalIgnoreCase) == true)
                    mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, 0);
                else
                    mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
                break;

            case "scroll":
                if (Math.Abs(input.Dy) > 0.01f)
                {
                    var wheelDelta = (int)Math.Round(input.Dy * 120 * factor);
                    mouse_event(MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)wheelDelta), 0);
                }
                if (Math.Abs(input.Dx) > 0.01f)
                {
                    var hDelta = (int)Math.Round(input.Dx * 120 * factor);
                    mouse_event(MOUSEEVENTF_HWHEEL, 0, 0, unchecked((uint)hDelta), 0);
                }
                break;

            case "zoom":
                keybd_event(0x11, 0, 0, 0); // Ctrl down
                var zoomDelta = (int)Math.Round(input.Dy * 120 * factor);
                mouse_event(MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)zoomDelta), 0);
                keybd_event(0x11, 0, KEYEVENTF_KEYUP, 0); // Ctrl up
                break;
        }
    }

    public void HandleKey(KeyInputPayload input)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(input.Key)) return;
        Enqueue(() => HandleKeyOnDesktop(input));
    }

    private static void HandleKeyOnDesktop(KeyInputPayload input)
    {
        var key = input.Key.Trim().ToLowerInvariant();
        byte vk = key switch
        {
            "esc" or "escape" => 0x1B,
            "tab" => 0x09,
            "shift" => 0x10,
            "ctrl" or "control" => 0x11,
            "win" or "windows" => 0x5B,
            "alt" => 0x12,
            "del" or "delete" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pgup" or "pageup" => 0x21,
            "pgdown" or "pagedown" or "pgdn" => 0x22,
            "enter" or "return" => 0x0D,
            "backspace" or "back" => 0x08,
            "space" => 0x20,
            "up" => 0x26,
            "down" => 0x28,
            "left" => 0x25,
            "right" => 0x27,
            _ => 0
        };

        if (vk == 0 && key.Length == 1)
        {
            var ch = char.ToUpperInvariant(key[0]);
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
                vk = (byte)ch;
        }

        if (vk != 0)
        {
            var mods = input.Modifiers ?? [];
            if (mods.Contains("ctrl", StringComparer.OrdinalIgnoreCase)) keybd_event(0x11, 0, 0, 0);
            if (mods.Contains("shift", StringComparer.OrdinalIgnoreCase)) keybd_event(0x10, 0, 0, 0);
            if (mods.Contains("alt", StringComparer.OrdinalIgnoreCase)) keybd_event(0x12, 0, 0, 0);
            if (mods.Contains("win", StringComparer.OrdinalIgnoreCase)) keybd_event(0x5B, 0, 0, 0);

            keybd_event(vk, 0, 0, 0);
            Thread.Sleep(15);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, 0);

            if (mods.Contains("win", StringComparer.OrdinalIgnoreCase)) keybd_event(0x5B, 0, KEYEVENTF_KEYUP, 0);
            if (mods.Contains("alt", StringComparer.OrdinalIgnoreCase)) keybd_event(0x12, 0, KEYEVENTF_KEYUP, 0);
            if (mods.Contains("shift", StringComparer.OrdinalIgnoreCase)) keybd_event(0x10, 0, KEYEVENTF_KEYUP, 0);
            if (mods.Contains("ctrl", StringComparer.OrdinalIgnoreCase)) keybd_event(0x11, 0, KEYEVENTF_KEYUP, 0);
        }
    }

    public void HandleText(string text)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(text)) return;
        Enqueue(() => KeySender.TypeText(text));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, nuint dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
}
