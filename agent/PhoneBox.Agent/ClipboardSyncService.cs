#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
#endif
using System.IO;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

public sealed class ClipboardItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [JsonPropertyName("type")] public string Type { get; set; } = "text"; // "text" or "image"
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class ClipboardSyncService
{
    private readonly ILogger<ClipboardSyncService> _log;
    private readonly PushStore _push;
    private readonly List<ClipboardItem> _history = [];
    private readonly Lock _lock = new();
    private string _lastContentHash = "";
    private long _ignoreClipboardUntilTicks = 0;

    public ClipboardSyncService(ILogger<ClipboardSyncService> log, PushStore push)
    {
        _log = log;
        _push = push;

#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            // Start background thread to poll clipboard changes safely
            var thread = new Thread(MonitorClipboard)
            {
                IsBackground = true,
                Name = "ClipboardMonitor"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
#endif
    }

    public IReadOnlyList<ClipboardItem> GetHistory()
    {
        lock (_lock) { return _history.Take(20).ToList(); }
    }

    public void SetFromPhone(string type, string content)
    {
        if (string.IsNullOrEmpty(content)) return;

        var item = new ClipboardItem
        {
            Type = type == "image" ? "image" : "text",
            Content = content
        };

        lock (_lock)
        {
            _history.Insert(0, item);
            if (_history.Count > 30) _history.RemoveAt(_history.Count - 1);
        }

#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            var thread = new Thread(() =>
            {
                try
                {
                    DesktopSession.AttachCurrentThread();
                    if (type == "image")
                    {
                        var norm = content.Contains(',') ? content : "data:image/png;base64," + content;
                        var bytes = Convert.FromBase64String(norm[(norm.IndexOf(',') + 1)..]);
                        using var ms = new MemoryStream(bytes);
                        using var bmp = new Bitmap(ms);
                        System.Windows.Forms.Clipboard.SetImage(bmp);
                        _lastContentHash = Hash("image:" + norm);
                        _ignoreClipboardUntilTicks = Environment.TickCount64 + 2000;
                    }
                    else
                    {
                        System.Windows.Forms.Clipboard.SetText(content);
                        _lastContentHash = Hash("text:" + content);
                    }
                }
                catch { }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join(1200);
        }
#endif

        _push.Emit("clipboard", System.Text.Json.JsonSerializer.SerializeToElement(item));
        PairingSecurityService.LogActivity("Clipboard", $"Synced {type} from phone to PC clipboard");
    }

#if WINDOWS
    private void MonitorClipboard()
    {
        DesktopSession.AttachCurrentThread();
        while (true)
        {
            try
            {
                Thread.Sleep(700);
                if (Environment.TickCount64 < _ignoreClipboardUntilTicks) continue;
                if (System.Windows.Forms.Clipboard.ContainsText())
                {
                    var text = System.Windows.Forms.Clipboard.GetText();
                    var hash = Hash("text:" + text);
                    if (!string.IsNullOrEmpty(text) && hash != _lastContentHash)
                    {
                        _lastContentHash = hash;
                        var item = new ClipboardItem { Type = "text", Content = text };
                        lock (_lock)
                        {
                            _history.Insert(0, item);
                            if (_history.Count > 30) _history.RemoveAt(_history.Count - 1);
                        }
                        _push.Emit("clipboard", System.Text.Json.JsonSerializer.SerializeToElement(item));
                    }
                }
                else if (System.Windows.Forms.Clipboard.ContainsImage())
                {
                    using var img = System.Windows.Forms.Clipboard.GetImage();
                    if (img is not null)
                    {
                        using var ms = new MemoryStream();
                        img.Save(ms, ImageFormat.Png);
                        if (ms.Length is > 0 and <= 2_500_000)
                        {
                            var b64 = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
                            var hash = Hash("image:" + b64);
                            if (hash != _lastContentHash)
                            {
                                _lastContentHash = hash;
                                var item = new ClipboardItem { Type = "image", Content = b64 };
                                lock (_lock)
                                {
                                    _history.Insert(0, item);
                                    if (_history.Count > 30) _history.RemoveAt(_history.Count - 1);
                                }
                                _push.Emit("clipboard", System.Text.Json.JsonSerializer.SerializeToElement(item));
                            }
                        }
                    }
                }
            }
            catch { }
        }
    }
#endif

    private static string Hash(string s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)));
}
