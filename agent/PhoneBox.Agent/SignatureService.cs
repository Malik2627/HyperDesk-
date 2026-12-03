using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

public sealed class SignatureService(ILogger<SignatureService> log)
{
    private static readonly string SignatureDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "HyperDesk",
        "signature"
    );

    public string SaveSignature(string base64Png, out string savedFileName)
    {
        Directory.CreateDirectory(SignatureDir);
        var bytes = ParseBase64Image(base64Png);
        var fileName = $"Signature_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        var fullPath = Path.Combine(SignatureDir, fileName);

        File.WriteAllBytes(fullPath, bytes);
        savedFileName = fileName;
        log.LogInformation("Saved signature to {Path}", fullPath);
        PairingSecurityService.LogActivity("Signature", $"Saved signature '{fileName}'");
        return fullPath;
    }

    public bool PasteSignature(string base64Png)
    {
#if WINDOWS
        try
        {
            var bytes = ParseBase64Image(base64Png);
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);

            // Copy to clipboard via STA Thread
            var thread = new Thread(() =>
            {
                try
                {
                    System.Windows.Forms.Clipboard.SetImage(img);
                }
                catch (Exception ex)
                {
                    log.LogWarning("Clipboard.SetImage failed: {Msg}", ex.Message);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join(1500);

            // Simulate Ctrl + V
            Thread.Sleep(80);
            keybd_event(0x11, 0, 0, 0); // Ctrl down
            keybd_event(0x56, 0, 0, 0); // V down
            Thread.Sleep(20);
            keybd_event(0x56, 0, 0x0002, 0); // V up
            keybd_event(0x11, 0, 0x0002, 0); // Ctrl up

            log.LogInformation("Pasted signature directly to PC active window");
            PairingSecurityService.LogActivity("Signature", "Pasted signature directly (Ctrl+V) into active window");
            return true;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Failed to paste signature");
            return false;
        }
#else
        return false;
#endif
    }

    private static byte[] ParseBase64Image(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        var commaIdx = input.IndexOf(',');
        var clean = commaIdx >= 0 ? input[(commaIdx + 1)..] : input;
        return Convert.FromBase64String(clean);
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
}

