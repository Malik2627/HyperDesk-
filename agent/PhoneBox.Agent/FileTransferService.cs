using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed class FileTransferService(ILogger<FileTransferService> log)
{
    private const int MaxBase64FileBytes = 20 * 1024 * 1024;
    private static readonly string TargetDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "HyperDesk"
    );

    public string DestinationFolder => TargetDir;

    public async Task<string> SaveBase64Async(string fileName, string data, string? deviceName = null)
    {
        if (string.IsNullOrWhiteSpace(data) || data.Length > (MaxBase64FileBytes * 4L / 3L) + 8)
            throw new InvalidDataException("File is empty or exceeds the 20 MB upload limit.");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(data); }
        catch (FormatException) { throw new InvalidDataException("The uploaded file data is not valid Base64."); }
        if (bytes.Length == 0 || bytes.Length > MaxBase64FileBytes)
            throw new InvalidDataException("File is empty or exceeds the 20 MB upload limit.");

        Directory.CreateDirectory(TargetDir);
        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = $"file_{DateTime.Now:yyyyMMdd_HHmmss}.bin";
        var destination = Path.Combine(TargetDir, safeName);
        var index = 1;
        while (File.Exists(destination))
        {
            destination = Path.Combine(TargetDir, $"{Path.GetFileNameWithoutExtension(safeName)}_{index++}{Path.GetExtension(safeName)}");
        }

        await File.WriteAllBytesAsync(destination, bytes);
        var phoneName = string.IsNullOrWhiteSpace(deviceName) ? "Android phone" : deviceName.Trim();
        log.LogInformation("Received file: {Path} ({Size} bytes) from {Device}", destination, bytes.Length, phoneName);
        ShowToastNotification(phoneName, Path.GetFileName(destination), destination);
        PairingSecurityService.LogActivity("File Transfer", $"Received '{Path.GetFileName(destination)}' from {phoneName}");
        return destination;
    }

    public async Task<List<string>> SaveFilesAsync(IFormFileCollection files, string? deviceName = null)
    {
        var savedPaths = new List<string>();
        Directory.CreateDirectory(TargetDir);

        var phoneName = string.IsNullOrWhiteSpace(deviceName) ? "Mobile device" : deviceName.Trim();

        foreach (var file in files)
        {
            if (file.Length == 0) continue;
            var safeName = Path.GetFileName(file.FileName);
            if (string.IsNullOrWhiteSpace(safeName)) safeName = $"file_{DateTime.Now:yyyyMMdd_HHmmss}.bin";

            var destPath = Path.Combine(TargetDir, safeName);
            // Handle name collision
            if (File.Exists(destPath))
            {
                var nameWithoutExt = Path.GetFileNameWithoutExtension(safeName);
                var ext = Path.GetExtension(safeName);
                var counter = 1;
                while (File.Exists(destPath))
                {
                    destPath = Path.Combine(TargetDir, $"{nameWithoutExt}_{counter}{ext}");
                    counter++;
                }
            }

            await using (var stream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await file.CopyToAsync(stream);
            }

            savedPaths.Add(destPath);
            log.LogInformation("Received file: {Path} ({Size} bytes) from {Device}", destPath, file.Length, phoneName);

            // Show Windows 11 style notification
            ShowToastNotification(phoneName, Path.GetFileName(destPath), destPath);
            PairingSecurityService.LogActivity("File Transfer", $"Received '{Path.GetFileName(destPath)}' from {phoneName}");
        }

        return savedPaths;
    }

    public static void ShowToastNotification(string deviceName, string fileName, string fullPath)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                // Try modern WinRT Toast Notification
                ShowWinRtToast(deviceName, fileName, fullPath);
            }
            catch (Exception ex)
            {
                // Fallback to Shell / PowerShell toast
                try
                {
                    ShowPowerShellToast(deviceName, fileName, fullPath);
                }
                catch { }
            }
        }
    }

    private static void ShowWinRtToast(string deviceName, string fileName, string fullPath)
    {
#if WINDOWS
        var urlArg = $"http://127.0.0.1:8765/api/files/open?path={Uri.EscapeDataString(fullPath)}";
        var xml = $@"
<toast>
    <visual>
        <binding template=""ToastGeneric"">
            <text>{System.Security.SecurityElement.Escape(deviceName)}</text>
            <text>File received</text>
            <text>{System.Security.SecurityElement.Escape(fileName)} was received from {System.Security.SecurityElement.Escape(deviceName)}.</text>
            <text placement=""attribution"">via Mobile devices</text>
        </binding>
    </visual>
    <actions>
        <action content=""Show in folder"" arguments=""{urlArg}"" activationType=""protocol""/>
    </actions>
</toast>";

        var xmlDoc = new Windows.Data.Xml.Dom.XmlDocument();
        xmlDoc.LoadXml(xml);
        var toast = new Windows.UI.Notifications.ToastNotification(xmlDoc);
        toast.Activated += (sender, args) =>
        {
            OpenFolderAndSelect(fullPath);
        };
        Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier("HyperDesk").Show(toast);
#endif
    }

    private static void ShowPowerShellToast(string deviceName, string fileName, string fullPath)
    {
        var urlArg = $"http://127.0.0.1:8765/api/files/open?path={Uri.EscapeDataString(fullPath)}";
        var script = $@"
[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
$xml = @""
<toast>
    <visual>
        <binding template=""ToastGeneric"">
            <text>{deviceName}</text>
            <text>File received</text>
            <text>{fileName} was received from {deviceName}.</text>
            <text placement=""attribution"">via Mobile devices</text>
        </binding>
    </visual>
    <actions>
        <action content=""Show in folder"" arguments=""{urlArg}"" activationType=""protocol""/>
    </actions>
</toast>
""@
$doc = New-Object Windows.Data.Xml.Dom.XmlDocument
$doc.LoadXml($xml)
$toast = New-Object Windows.UI.Notifications.ToastNotification $doc
[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('HyperDesk').Show($toast)
";
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script }
        };
        Process.Start(psi);
    }

    public static void OpenFolderAndSelect(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{TargetDir}\"") { UseShellExecute = true });
            }
        }
        catch { }
    }
}

