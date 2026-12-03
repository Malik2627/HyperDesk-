using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Watches Windows UI focus via UI Automation + GetGUIThreadInfo and notifies the connected phone
/// whenever the user places the cursor inside an editable text box on the laptop.
/// </summary>
public sealed class TextFocusMonitor(PushStore push, ILogger<TextFocusMonitor> log) : BackgroundService
{
    private Thread? _thread;

    protected override Task ExecuteAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
        _thread = new Thread(() => RunLoop(ct)) { IsBackground = true, Name = "text-focus-monitor" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        return Task.CompletedTask;
    }

    private void RunLoop(CancellationToken ct)
    {
#if WINDOWS
        DesktopSession.AttachCurrentThread();
        IUIAutomation? uia = null;
        try { uia = (IUIAutomation)new CUIAutomationClass(); }
        catch (Exception ex) { log.LogDebug(ex, "UIAutomation unavailable"); return; }

        bool wasActive = false;
        string lastKey = "";
        int inactiveTicks = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(300);
                if (ct.IsCancellationRequested) break;
                if (PairingSecurityService.GetPairedDevice() is null)
                {
                    wasActive = false;
                    lastKey = "";
                    inactiveTicks = 0;
                    continue;
                }

                var (isTextBox, key, appName, label) = ProbeFocusedElement(uia);
                if (isTextBox)
                {
                    inactiveTicks = 0;
                    if (!wasActive || key != lastKey)
                    {
                        wasActive = true;
                        lastKey = key;
                        push.Emit("text-focus", JsonSerializer.SerializeToElement(new
                        {
                            active = true,
                            app = appName,
                            label,
                            key
                        }));
                    }
                }
                else if (wasActive)
                {
                    if (++inactiveTicks >= 2)
                    {
                        wasActive = false;
                        lastKey = "";
                        inactiveTicks = 0;
                        push.Emit("text-focus", JsonSerializer.SerializeToElement(new { active = false }));
                    }
                }
            }
            catch (ThreadInterruptedException) { break; }
            catch { }
        }
#endif
    }

#if WINDOWS
    private static (bool IsTextBox, string Key, string App, string Label) ProbeFocusedElement(IUIAutomation uia)
    {
        IUIAutomationElement? el = null;
        try
        {
            if (uia.GetFocusedElement(out el) != 0 || el is null) return (false, "", "", "");

            el.GetCurrentPropertyValue(UIA_ControlTypePropertyId, out var ctObj);
            int controlType = ctObj is int c ? c : 0;

            el.GetCurrentPropertyValue(UIA_IsEnabledPropertyId, out var enObj);
            if (enObj is bool en && !en) return (false, "", "", "");

            el.GetCurrentPropertyValue(UIA_HasKeyboardFocusPropertyId, out var kfObj);
            if (kfObj is bool kf && !kf) return (false, "", "", "");

            bool editable = false;
            if (controlType == UIA_EditControlTypeId)
            {
                editable = !IsValueReadOnly(el);
            }
            else if (controlType == UIA_ComboBoxControlTypeId)
            {
                editable = HasWritableValuePattern(el) || HasCaretBlinking();
            }
            else if (controlType == UIA_DocumentControlTypeId)
            {
                // Editable documents (Notepad, Word, VS Code, web contenteditable/textarea):
                // check writable ValuePattern or an active blinking text caret.
                editable = HasWritableValuePattern(el) || HasCaretBlinking();
            }

            if (!editable) return (false, "", "", "");

            el.GetCurrentPropertyValue(UIA_ProcessIdPropertyId, out var pidObj);
            int pid = pidObj is int p ? p : 0;
            string appName = "Laptop";
            if (pid > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    appName = proc.ProcessName;
                }
                catch { }
            }

            el.GetCurrentPropertyValue(UIA_NamePropertyId, out var nameObj);
            string label = (nameObj as string)?.Trim() ?? "";
            if (label.Length > 48) label = label[..48];

            el.GetCurrentPropertyValue(UIA_NativeWindowHandlePropertyId, out var hwndObj);
            el.GetCurrentPropertyValue(UIA_AutomationIdPropertyId, out var aidObj);
            string key = $"{pid}:{hwndObj}:{controlType}:{aidObj}:{label}";

            return (true, key, appName, label);
        }
        catch
        {
            return (false, "", "", "");
        }
        finally
        {
            if (el is not null && Marshal.IsComObject(el)) Marshal.ReleaseComObject(el);
        }
    }

    private static bool IsValueReadOnly(IUIAutomationElement el)
    {
        if (el.GetCurrentPattern(UIA_ValuePatternId, out var patObj) == 0 && patObj is IUIAutomationValuePattern vp)
        {
            try { return vp.CurrentIsReadOnly != 0; }
            catch { }
            finally { if (Marshal.IsComObject(vp)) Marshal.ReleaseComObject(vp); }
        }
        return false;
    }

    private static bool HasWritableValuePattern(IUIAutomationElement el)
    {
        if (el.GetCurrentPattern(UIA_ValuePatternId, out var patObj) == 0 && patObj is IUIAutomationValuePattern vp)
        {
            try { return vp.CurrentIsReadOnly == 0; }
            catch { return false; }
            finally { if (Marshal.IsComObject(vp)) Marshal.ReleaseComObject(vp); }
        }
        return false;
    }

    private static bool HasCaretBlinking()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(0, ref info)) return false;
        return (info.flags & GUI_CARETBLINKING) != 0 || info.hwndCaret != nint.Zero;
    }

    private const int UIA_ControlTypePropertyId = 30003;
    private const int UIA_NamePropertyId = 30005;
    private const int UIA_HasKeyboardFocusPropertyId = 30008;
    private const int UIA_IsEnabledPropertyId = 30010;
    private const int UIA_AutomationIdPropertyId = 30011;
    private const int UIA_ProcessIdPropertyId = 30002;
    private const int UIA_NativeWindowHandlePropertyId = 30020;

    private const int UIA_ComboBoxControlTypeId = 50003;
    private const int UIA_EditControlTypeId = 50004;
    private const int UIA_DocumentControlTypeId = 50030;
    private const int UIA_ValuePatternId = 10002;
    private const uint GUI_CARETBLINKING = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public nint hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")]
    private class CUIAutomationClass { }

    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements(); void CompareRuntimeIds(); void GetRootElement();
        void ElementFromHandle(); void ElementFromPoint();
        [PreserveSig] int GetFocusedElement([MarshalAs(UnmanagedType.Interface)] out IUIAutomationElement element);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus(); void GetRuntimeId(); void FindFirst(); void FindAll();
        void FindFirstBuildCache(); void FindAllBuildCache(); void BuildUpdatedCache();
        [PreserveSig] int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object retVal);
        void GetCurrentPropertyValueEx(); void GetCachedPropertyValue(); void GetCachedPropertyValueEx();
        void GetCurrentPatternAs(); void GetCachedPatternAs();
        [PreserveSig] int GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object patternObject);
    }

    [ComImport, Guid("A94CD8B1-0844-4CD6-9D2D-640537AB39E9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationValuePattern
    {
        void SetValue([MarshalAs(UnmanagedType.BStr)] string val);
        string CurrentValue { [return: MarshalAs(UnmanagedType.BStr)] get; }
        int CurrentIsReadOnly { get; }
    }
#endif
}
