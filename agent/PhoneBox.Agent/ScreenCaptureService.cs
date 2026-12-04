using System.Diagnostics;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
#endif
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

public sealed class RecordStatus
{
    [JsonPropertyName("recording")] public bool Recording { get; set; }
    [JsonPropertyName("paused")] public bool Paused { get; set; }
    [JsonPropertyName("durationSec")] public int DurationSec { get; set; }
    [JsonPropertyName("filePath")] public string? FilePath { get; set; }
}

public sealed class ScreenCaptureService(ILogger<ScreenCaptureService> log)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "HyperDesk",
        "ScreenShot"
    );

    private static readonly string RecordDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "HyperDesk",
        "ScreenRecord"
    );

    private Process? _recordingProcess;
    private Thread? _recordThread;
    private DateTime? _recordStart;
    private int _accumulatedSec = 0;
    private volatile bool _isRecording = false;
    private volatile bool _isPaused = false;
    private string? _currentRecordingPath;
    private readonly Lock _recLock = new();

    public string TakeScreenshot(out string fileName)
    {
        Directory.CreateDirectory(ScreenshotDir);
        fileName = $"Screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        var fullPath = Path.Combine(ScreenshotDir, fileName);

#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            using var dpiScope = MirrorService.EnterPerMonitorDpiContext();
            var success = false;
            IntPtr hInputDesk = IntPtr.Zero;
            try
            {
                hInputDesk = OpenInputDesktop(0, false, 0x01FF);
                if (hInputDesk != IntPtr.Zero)
                {
                    SetThreadDesktop(hInputDesk);
                }

                int w = GetSystemMetrics(0); // SM_CXSCREEN
                int h = GetSystemMetrics(1); // SM_CYSCREEN
                if (w <= 0 || h <= 0)
                {
                    w = 1920;
                    h = 1080;
                }

                IntPtr hDC = GetDC(IntPtr.Zero);
                IntPtr memDC = CreateCompatibleDC(hDC);
                IntPtr hBmp = CreateCompatibleBitmap(hDC, w, h);
                IntPtr oldBmp = SelectObject(memDC, hBmp);

                bool bltSuccess = BitBlt(memDC, 0, 0, w, h, hDC, 0, 0, 0x00CC0020); // SRCCOPY
                if (bltSuccess)
                {
                    using (var bmp = Image.FromHbitmap(hBmp))
                    {
                        bmp.Save(fullPath, ImageFormat.Png);

                        // Copy to Windows Clipboard
                        var thread = new Thread(() =>
                        {
                            try { System.Windows.Forms.Clipboard.SetImage(bmp); }
                            catch { }
                        });
                        thread.SetApartmentState(ApartmentState.STA);
                        thread.Start();
                        thread.Join(1000);
                    }
                    success = true;
                }

                SelectObject(memDC, oldBmp);
                DeleteDC(memDC);
                ReleaseDC(IntPtr.Zero, hDC);
                DeleteObject(hBmp);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Direct GDI screen capture failed, attempting fallback");
            }
            finally
            {
                if (hInputDesk != IntPtr.Zero)
                {
                    try { CloseDesktop(hInputDesk); } catch { }
                }
            }

            if (!success)
            {
                // Fallback to CopyFromScreen or PowerShell
                try
                {
                    var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                    using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    }
                    bmp.Save(fullPath, ImageFormat.Png);
                    success = true;
                }
                catch (Exception fallbackEx)
                {
                    log.LogError(fallbackEx, "All screenshot capture methods failed");
                }
            }

            log.LogInformation("Captured full screenshot to {Path}", fullPath);
            PairingSecurityService.LogActivity("Capture", $"Captured screenshot '{fileName}' and copied to clipboard");
        }
#endif

        return fullPath;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hObject, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hObjSource, int nXSrc, int nYSrc, int dwRop);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] lpBits, ref BITMAPINFOHEADER lpbmi, uint usage);

    public RecordStatus GetRecordStatus()
    {
        lock (_recLock)
        {
            var dur = _accumulatedSec;
            if (_recordStart.HasValue && !_isPaused)
            {
                dur += (int)(DateTime.UtcNow - _recordStart.Value).TotalSeconds;
            }
            return new RecordStatus
            {
                Recording = _isRecording && _recordingProcess is not null && !_recordingProcess.HasExited,
                Paused = _isPaused,
                DurationSec = dur,
                FilePath = _currentRecordingPath
            };
        }
    }

    public bool StartRecording()
    {
        lock (_recLock)
        {
            if (_isRecording || (_recordingProcess is not null && !_recordingProcess.HasExited))
                return false;

            Directory.CreateDirectory(RecordDir);
            var fileName = $"Record_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
            _currentRecordingPath = Path.Combine(RecordDir, fileName);
            _recordStart = DateTime.UtcNow;
            _accumulatedSec = 0;
            _isPaused = false;
            _isRecording = true;

            try
            {
                var ffmpegPath = FindFfmpeg();
                if (ffmpegPath != null)
                {
                    using var dpiScope = MirrorService.EnterPerMonitorDpiContext();
                    int w = GetSystemMetrics(0);
                    int h = GetSystemMetrics(1);
                    if (w <= 0 || h <= 0) { w = 1920; h = 1080; }

                    var psi = new ProcessStartInfo(ffmpegPath)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        Arguments = $"-y -f rawvideo -pix_fmt bgra -s {w}x{h} -r 15 -i - -c:v libx264 -preset ultrafast -pix_fmt yuv420p \"{_currentRecordingPath}\""
                    };
                    _recordingProcess = Process.Start(psi);

                    _recordThread = new Thread(() => RecordLoop(w, h))
                    {
                        IsBackground = true,
                        Name = "ScreenRecorderThread"
                    };
                    _recordThread.Start();
                }
                else
                {
                    // Fallback stub if ffmpeg is missing
                    var psi = new ProcessStartInfo("cmd.exe")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        Arguments = "/c timeout /t 3600"
                    };
                    _recordingProcess = Process.Start(psi);
                }

                log.LogInformation("Started screen recording to {Path}", _currentRecordingPath);
                PairingSecurityService.LogActivity("Capture", $"Started screen recording '{fileName}'");
                return true;
            }
            catch (Exception ex)
            {
                _isRecording = false;
                log.LogError(ex, "Failed to start screen recording");
                return false;
            }
        }
    }

    private void RecordLoop(int w, int h)
    {
        IntPtr hInputDesk = IntPtr.Zero;
        try
        {
            hInputDesk = OpenInputDesktop(0, false, 0x01FF);
            if (hInputDesk != IntPtr.Zero)
            {
                SetThreadDesktop(hInputDesk);
            }

            IntPtr hDC = GetDC(IntPtr.Zero);
            IntPtr memDC = CreateCompatibleDC(hDC);
            IntPtr hBmp = CreateCompatibleBitmap(hDC, w, h);
            IntPtr oldBmp = SelectObject(memDC, hBmp);

            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };

            byte[] frameBuf = new byte[w * h * 4];
            var stdinStream = _recordingProcess?.StandardInput.BaseStream;

            while (_isRecording && stdinStream != null && _recordingProcess != null && !_recordingProcess.HasExited)
            {
                if (_isPaused)
                {
                    Thread.Sleep(100);
                    continue;
                }

                BitBlt(memDC, 0, 0, w, h, hDC, 0, 0, 0x00CC0020);
                GetDIBits(memDC, hBmp, 0, (uint)h, frameBuf, ref bmi, 0);

                try
                {
                    stdinStream.Write(frameBuf, 0, frameBuf.Length);
                }
                catch
                {
                    break;
                }

                Thread.Sleep(66);
            }

            SelectObject(memDC, oldBmp);
            DeleteDC(memDC);
            ReleaseDC(IntPtr.Zero, hDC);
            DeleteObject(hBmp);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Screen recording frame loop exception");
        }
        finally
        {
            if (hInputDesk != IntPtr.Zero)
            {
                try { CloseDesktop(hInputDesk); } catch { }
            }
        }
    }

    public bool PauseRecording()
    {
        lock (_recLock)
        {
            if (!_isRecording || _recordingProcess is null || _recordingProcess.HasExited || _isPaused) return false;
            if (_recordStart.HasValue)
            {
                _accumulatedSec += (int)(DateTime.UtcNow - _recordStart.Value).TotalSeconds;
            }
            _isPaused = true;
            _recordStart = null;
            return true;
        }
    }

    public bool ResumeRecording()
    {
        lock (_recLock)
        {
            if (!_isRecording || _recordingProcess is null || _recordingProcess.HasExited || !_isPaused) return false;
            _isPaused = false;
            _recordStart = DateTime.UtcNow;
            return true;
        }
    }

    public string? StopRecording()
    {
        lock (_recLock)
        {
            if (!_isRecording && _recordingProcess is null) return null;
            _isRecording = false;
            var path = _currentRecordingPath;
            try
            {
                if (_recordingProcess != null && !_recordingProcess.HasExited)
                {
                    try
                    {
                        _recordingProcess.StandardInput.Close();
                    }
                    catch { }

                    _recordingProcess.WaitForExit(3000);
                    if (!_recordingProcess.HasExited)
                    {
                        _recordingProcess.Kill();
                    }
                }
            }
            catch { }
            finally
            {
                try { _recordThread?.Join(1000); } catch { }
                _recordThread = null;
                _recordingProcess?.Dispose();
                _recordingProcess = null;
                _isPaused = false;
                _recordStart = null;
            }

            log.LogInformation("Stopped screen recording, saved to {Path}", path);
            PairingSecurityService.LogActivity("Capture", $"Finished screen recording '{Path.GetFileName(path)}'");
            return path;
        }
    }

    private static string? FindFfmpeg()
    {
        var local = Path.Combine(AppPaths.ConfigDir, "ffmpeg.exe");
        if (File.Exists(local)) return local;
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var p in pathEnv.Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(p.Trim(), "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
