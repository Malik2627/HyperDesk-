using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
#if WINDOWS
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
#endif

namespace PhoneBox.Agent;

public sealed class MirrorStatus
{
    [JsonPropertyName("screenActive")] public bool ScreenActive { get; set; }
    [JsonPropertyName("cameraActive")] public bool CameraActive { get; set; }
    [JsonPropertyName("hasCamera")] public bool HasCamera { get; set; }
    [JsonPropertyName("cameraName")] public string? CameraName { get; set; }
    [JsonPropertyName("cameraError")] public string? CameraError { get; set; }
    [JsonPropertyName("screenWidth")] public int ScreenWidth { get; set; }
    [JsonPropertyName("screenHeight")] public int ScreenHeight { get; set; }
}

public sealed class MirrorFrameResult
{
    public bool Ok { get; init; }
    public byte[]? Bytes { get; init; }
    public string? Error { get; init; }
    public int StatusCode { get; init; } = 200;
}

/// <summary>
/// Captures real-time desktop screen frames and webcam frames as JPEG images for the Android Mirror view.
/// </summary>
public sealed class MirrorService(ILogger<MirrorService> log) : IDisposable
{
    private readonly SemaphoreSlim _camGate = new(1, 1);
    private long _screenActiveUntilMs;
    private long _cameraActiveUntilMs;
    private System.Threading.Timer? _idleTimer;

#if WINDOWS
    private readonly object _screenGate = new();
    private byte[]? _lastScreenJpeg;
    private long _lastScreenAtMs;
    private int _lastScreenMaxW;
    private int _lastScreenQuality;

    private byte[]? _lastCameraJpeg;
    private long _lastCameraFrameMs;
    private string? _cameraName;
    private string? _cameraError;
    private int _cameraEncoding;

    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private static readonly ImageCodecInfo? JpegEncoder = ImageCodecInfo
        .GetImageEncoders()
        .FirstOrDefault(e => e.FormatID == ImageFormat.Jpeg.Guid);
#endif

    public async Task<MirrorStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var now = Environment.TickCount64;
        var (w, h) = GetPrimaryOrVirtualScreenSize();
        bool hasCam = false;
        string? camName = null;
        string? camErr = null;

#if WINDOWS
        camName = _cameraName;
        camErr = _cameraError;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(ct);
                hasCam = devices.Count > 0;
                if (string.IsNullOrWhiteSpace(camName) && hasCam)
                    camName = devices[0].Name;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogDebug(ex, "Could not enumerate video capture devices");
            }
        }
#endif

        return new MirrorStatus
        {
            ScreenActive = now < Volatile.Read(ref _screenActiveUntilMs),
            CameraActive = IsCameraRunning() && now < Volatile.Read(ref _cameraActiveUntilMs),
            HasCamera = hasCam,
            CameraName = camName,
            CameraError = camErr,
            ScreenWidth = w,
            ScreenHeight = h
        };
    }

    public void StartScreen()
    {
        Volatile.Write(ref _screenActiveUntilMs, Environment.TickCount64 + 15_000);
    }

    public void StopScreen()
    {
        Volatile.Write(ref _screenActiveUntilMs, 0);
#if WINDOWS
        lock (_screenGate)
        {
            _lastScreenJpeg = null;
            _lastScreenAtMs = 0;
        }
#endif
    }

    public Task<MirrorFrameResult> CaptureScreenFrameAsync(int maxWidth = 1280, int quality = 65, CancellationToken ct = default)
    {
        maxWidth = Math.Clamp(maxWidth, 320, 2560);
        quality = Math.Clamp(quality, 25, 95);
        Volatile.Write(ref _screenActiveUntilMs, Environment.TickCount64 + 10_000);

#if WINDOWS
        if (!OperatingSystem.IsWindows())
            return Task.FromResult(new MirrorFrameResult { Ok = false, StatusCode = 501, Error = "Screen mirror requires Windows." });

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            lock (_screenGate)
            {
                var now = Environment.TickCount64;
                if (_lastScreenJpeg is { Length: > 0 } cached
                    && now - _lastScreenAtMs < 28
                    && _lastScreenMaxW == maxWidth
                    && _lastScreenQuality == quality)
                {
                    return new MirrorFrameResult { Ok = true, Bytes = cached };
                }

                try
                {
                    var jpeg = CaptureDesktopJpeg(maxWidth, quality);
                    if (jpeg is not { Length: > 0 })
                        return new MirrorFrameResult { Ok = false, StatusCode = 503, Error = "Screen capture returned empty frame." };

                    _lastScreenJpeg = jpeg;
                    _lastScreenAtMs = Environment.TickCount64;
                    _lastScreenMaxW = maxWidth;
                    _lastScreenQuality = quality;
                    return new MirrorFrameResult { Ok = true, Bytes = jpeg };
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Live screen capture failed");
                    return new MirrorFrameResult { Ok = false, StatusCode = 503, Error = ex.Message };
                }
            }
        }, ct);
#else
        return Task.FromResult(new MirrorFrameResult { Ok = false, StatusCode = 501, Error = "Screen mirror requires Windows." });
#endif
    }

    public async Task<(bool Ok, string? CameraName, string? Error)> StartCameraAsync(CancellationToken ct = default)
    {
        Volatile.Write(ref _cameraActiveUntilMs, Environment.TickCount64 + 15_000);
        EnsureIdleTimer();

#if WINDOWS
        if (!OperatingSystem.IsWindows())
            return (false, null, "Camera mirror is only supported on Windows.");

        await _camGate.WaitAsync(ct);
        try
        {
            if (_capture is not null && _reader is not null)
                return (true, _cameraName, null);

            _cameraError = null;
            var groups = await MediaFrameSourceGroup.FindAllAsync().AsTask(ct);
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(ct);

            string? targetDeviceId = null;
            string? targetName = null;
            MediaFrameSourceInfo? chosenInfo = null;

            foreach (var g in groups)
            {
                var color = g.SourceInfos.FirstOrDefault(s =>
                    s.SourceKind == MediaFrameSourceKind.Color
                    && (s.MediaStreamType == MediaStreamType.VideoPreview || s.MediaStreamType == MediaStreamType.VideoRecord));
                if (color is not null)
                {
                    targetDeviceId = g.Id;
                    targetName = g.DisplayName;
                    chosenInfo = color;
                    break;
                }
            }

            if (targetDeviceId is null && devices.Count > 0)
            {
                targetDeviceId = devices[0].Id;
                targetName = devices[0].Name;
            }

            if (targetDeviceId is null)
            {
                _cameraError = "No camera found on this PC.";
                return (false, null, _cameraError);
            }

            MediaCapture? cap = null;
            Exception? lastEx = null;
            foreach (var sharingMode in new[] { MediaCaptureSharingMode.ExclusiveControl, MediaCaptureSharingMode.SharedReadOnly })
            {
                try
                {
                    cap = new MediaCapture();
                    var settings = new MediaCaptureInitializationSettings
                    {
                        VideoDeviceId = targetDeviceId,
                        StreamingCaptureMode = StreamingCaptureMode.Video,
                        MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                        SharingMode = sharingMode
                    };
                    await cap.InitializeAsync(settings).AsTask(ct);
                    lastEx = null;
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastEx = ex;
                    try { cap?.Dispose(); } catch { }
                    cap = null;
                }
            }

            if (cap is null)
            {
                _cameraError = HumanizeCameraError(lastEx);
                return (false, targetName, _cameraError);
            }

            MediaFrameSource? source = chosenInfo is not null && cap.FrameSources.TryGetValue(chosenInfo.Id, out var matched)
                ? matched
                : cap.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);

            if (source is null)
            {
                cap.Dispose();
                _cameraError = "No color video stream available on this camera.";
                return (false, targetName, _cameraError);
            }

            try
            {
                var bestFormat = source.SupportedFormats
                    .Where(f => f.VideoFormat is { Width: >= 480 and <= 1280 })
                    .OrderBy(f => Math.Abs((int)f.VideoFormat.Width - 960))
                    .FirstOrDefault();
                if (bestFormat is not null)
                    await source.SetFormatAsync(bestFormat).AsTask(ct);
            }
            catch
            {
                // Ignore format change failure when running in SharedReadOnly mode
            }

            var reader = await cap.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8).AsTask(ct);
            reader.FrameArrived += OnCameraFrameArrived;
            var status = await reader.StartAsync().AsTask(ct);
            if (status != MediaFrameReaderStartStatus.Success)
            {
                reader.FrameArrived -= OnCameraFrameArrived;
                reader.Dispose();
                cap.Dispose();
                _cameraError = $"Failed to start camera stream ({status}).";
                return (false, targetName, _cameraError);
            }

            _capture = cap;
            _reader = reader;
            _cameraName = targetName ?? "PC Camera";
            _cameraError = null;
            log.LogInformation("Started PC camera mirror stream: {Camera}", _cameraName);
            return (true, _cameraName, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _cameraError = HumanizeCameraError(ex);
            log.LogWarning(ex, "Failed starting camera capture");
            return (false, null, _cameraError);
        }
        finally
        {
            _camGate.Release();
        }
#else
        return (false, null, "Camera mirror requires Windows.");
#endif
    }

    public async Task StopCameraAsync()
    {
        Volatile.Write(ref _cameraActiveUntilMs, 0);
#if WINDOWS
        await _camGate.WaitAsync();
        try
        {
            await DisposeCameraLockedAsync();
        }
        finally
        {
            _camGate.Release();
        }
#else
        await Task.CompletedTask;
#endif
    }

    public async Task<MirrorFrameResult> GetCameraFrameAsync(CancellationToken ct = default)
    {
        Volatile.Write(ref _cameraActiveUntilMs, Environment.TickCount64 + 10_000);
        EnsureIdleTimer();

#if WINDOWS
        if (!OperatingSystem.IsWindows())
            return new MirrorFrameResult { Ok = false, StatusCode = 501, Error = "Camera mirror requires Windows." };

        if (!IsCameraRunning())
        {
            var started = await StartCameraAsync(ct);
            if (!started.Ok)
                return new MirrorFrameResult { Ok = false, StatusCode = 503, Error = started.Error ?? "Could not open camera." };
        }

        // Wait briefly for the very first camera frame if just started
        var deadline = Environment.TickCount64 + 2200;
        while (Volatile.Read(ref _lastCameraJpeg) is null && Environment.TickCount64 < deadline && !ct.IsCancellationRequested)
        {
            if (_cameraError is not null)
                return new MirrorFrameResult { Ok = false, StatusCode = 503, Error = _cameraError };
            await Task.Delay(35, ct);
        }

        var bytes = Volatile.Read(ref _lastCameraJpeg);
        if (bytes is null || bytes.Length == 0)
            return new MirrorFrameResult { Ok = false, StatusCode = 503, Error = _cameraError ?? "Waiting for camera frame..." };

        return new MirrorFrameResult { Ok = true, Bytes = bytes };
#else
        return await Task.FromResult(new MirrorFrameResult { Ok = false, StatusCode = 501, Error = "Camera mirror requires Windows." });
#endif
    }

    private void EnsureIdleTimer()
    {
        _idleTimer ??= new System.Threading.Timer(_ => _ = CleanupIfIdleAsync(), null, 3000, 3000);
    }

    private async Task CleanupIfIdleAsync()
    {
        if (IsCameraRunning() && Environment.TickCount64 > Volatile.Read(ref _cameraActiveUntilMs))
        {
            await StopCameraAsync();
        }
    }

    private bool IsCameraRunning()
    {
#if WINDOWS
        return _capture is not null && _reader is not null;
#else
        return false;
#endif
    }

#if WINDOWS
    private void OnCameraFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (Interlocked.CompareExchange(ref _cameraEncoding, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var frame = sender.TryAcquireLatestFrame();
                var rawBmp = frame?.VideoMediaFrame?.SoftwareBitmap;
                if (rawBmp is null) return;

                var now = Environment.TickCount64;
                if (now - Volatile.Read(ref _lastCameraFrameMs) < 30)
                    return;

                SoftwareBitmap? converted = null;
                try
                {
                    SoftwareBitmap src = rawBmp;
                    if (rawBmp.BitmapPixelFormat != BitmapPixelFormat.Bgra8 || rawBmp.BitmapAlphaMode != BitmapAlphaMode.Ignore)
                    {
                        converted = SoftwareBitmap.Convert(rawBmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                        src = converted;
                    }

                    using var ras = new InMemoryRandomAccessStream();
                    var props = new BitmapPropertySet
                    {
                        { "ImageQuality", new BitmapTypedValue(0.75f, PropertyType.Single) }
                    };
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, ras, props);
                    encoder.SetSoftwareBitmap(src);
                    await encoder.FlushAsync();

                    ras.Seek(0);
                    var len = (int)ras.Size;
                    if (len > 0)
                    {
                        var buf = new byte[len];
                        await ras.ReadAsync(buf.AsBuffer(), (uint)len, InputStreamOptions.None);
                        Volatile.Write(ref _lastCameraJpeg, buf);
                        Volatile.Write(ref _lastCameraFrameMs, Environment.TickCount64);
                    }
                }
                finally
                {
                    converted?.Dispose();
                    rawBmp.Dispose();
                }
            }
            catch (Exception ex)
            {
                log.LogDebug(ex, "Camera frame encode error");
            }
            finally
            {
                Interlocked.Exchange(ref _cameraEncoding, 0);
            }
        });
    }

    private async Task DisposeCameraLockedAsync()
    {
        try
        {
            if (_reader is not null)
            {
                _reader.FrameArrived -= OnCameraFrameArrived;
                try { await _reader.StopAsync(); } catch { }
                _reader.Dispose();
                _reader = null;
            }
        }
        catch { }

        try
        {
            _capture?.Dispose();
        }
        catch { }
        _capture = null;
        Volatile.Write(ref _lastCameraJpeg, null);
        Volatile.Write(ref _lastCameraFrameMs, 0);
    }

    private static string HumanizeCameraError(Exception? ex)
    {
        if (ex is UnauthorizedAccessException)
            return "Camera access denied. Enable camera access in Windows Privacy Settings.";
        var msg = ex?.Message ?? "Unable to access PC camera.";
        if (msg.Contains("0x80070005", StringComparison.OrdinalIgnoreCase))
            return "Camera access denied. Enable camera access in Windows Privacy Settings.";
        if (msg.Contains("0xC00D3704", StringComparison.OrdinalIgnoreCase) || msg.Contains("in use", StringComparison.OrdinalIgnoreCase))
            return "Camera is currently in use by another app.";
        return msg;
    }

    private static byte[]? CaptureDesktopJpeg(int maxWidth, int quality)
    {
        using var dpiScope = EnterPerMonitorDpiContext();
        IntPtr hInputDesk = IntPtr.Zero;
        try
        {
            hInputDesk = OpenInputDesktop(0, false, 0x01FF);
            if (hInputDesk != IntPtr.Zero)
                SetThreadDesktop(hInputDesk);

            int vx = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
            int vy = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
            int vw = GetSystemMetrics(78); // SM_CXVIRTUALSCREEN
            int vh = GetSystemMetrics(79); // SM_CYVIRTUALSCREEN
            if (vw <= 0 || vh <= 0)
            {
                vx = 0; vy = 0;
                vw = Math.Max(1, GetSystemMetrics(0));
                vh = Math.Max(1, GetSystemMetrics(1));
            }

            IntPtr hDC = GetDC(IntPtr.Zero);
            IntPtr memDC = CreateCompatibleDC(hDC);
            IntPtr hBmp = CreateCompatibleBitmap(hDC, vw, vh);
            IntPtr oldBmp = SelectObject(memDC, hBmp);

            try
            {
                if (!BitBlt(memDC, 0, 0, vw, vh, hDC, vx, vy, 0x40CC0020)) // SRCCOPY | CAPTUREBLT
                    BitBlt(memDC, 0, 0, vw, vh, hDC, vx, vy, 0x00CC0020);

                // Draw hardware cursor on mirrored desktop
                var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
                if (GetCursorInfo(ref ci) && (ci.flags & 1) != 0 && ci.hCursor != IntPtr.Zero)
                {
                    int hotX = 0, hotY = 0;
                    if (GetIconInfo(ci.hCursor, out var ii))
                    {
                        hotX = ii.xHotspot;
                        hotY = ii.yHotspot;
                        if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                        if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                    }
                    DrawIconEx(memDC, ci.ptScreenPos.X - vx - hotX, ci.ptScreenPos.Y - vy - hotY, ci.hCursor, 0, 0, 0, IntPtr.Zero, 0x0003);
                }

                using var fullBmp = Image.FromHbitmap(hBmp);
                Bitmap finalBmp = fullBmp;
                Bitmap? scaledBmp = null;

                if (vw > maxWidth)
                {
                    int dstW = maxWidth;
                    int dstH = Math.Max(1, (int)Math.Round(vh * (dstW / (double)vw)));
                    scaledBmp = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb);
                    using var g = Graphics.FromImage(scaledBmp);
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.CompositingQuality = CompositingQuality.HighSpeed;
                    g.DrawImage(fullBmp, 0, 0, dstW, dstH);
                    finalBmp = scaledBmp;
                }

                try
                {
                    using var ms = new MemoryStream();
                    if (JpegEncoder is not null)
                    {
                        using var ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                        finalBmp.Save(ms, JpegEncoder, ep);
                    }
                    else
                    {
                        finalBmp.Save(ms, ImageFormat.Jpeg);
                    }
                    return ms.ToArray();
                }
                finally
                {
                    scaledBmp?.Dispose();
                }
            }
            finally
            {
                SelectObject(memDC, oldBmp);
                DeleteDC(memDC);
                ReleaseDC(IntPtr.Zero, hDC);
                DeleteObject(hBmp);
            }
        }
        finally
        {
            if (hInputDesk != IntPtr.Zero)
            {
                try { CloseDesktop(hInputDesk); } catch { }
            }
        }
    }
#endif

    private static (int W, int H) GetPrimaryOrVirtualScreenSize()
    {
        if (!OperatingSystem.IsWindows()) return (0, 0);
        using var dpiScope = EnterPerMonitorDpiContext();
        int vw = GetSystemMetrics(78);
        int vh = GetSystemMetrics(79);
        if (vw > 0 && vh > 0) return (vw, vh);
        return (Math.Max(1, GetSystemMetrics(0)), Math.Max(1, GetSystemMetrics(1)));
    }

    internal static void EnableProcessPerMonitorDpi()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { SetProcessDpiAwarenessContext(DpiAwarenessContextPerMonitorV2); } catch { }
    }

    internal static IDisposable EnterPerMonitorDpiContext()
    {
        if (!OperatingSystem.IsWindows()) return NoopScope.Instance;
        try
        {
            var prev = SetThreadDpiAwarenessContext(DpiAwarenessContextPerMonitorV2);
            return prev != IntPtr.Zero ? new DpiContextScope(prev) : NoopScope.Instance;
        }
        catch
        {
            return NoopScope.Instance;
        }
    }

    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();
        public void Dispose() { }
    }

    private sealed class DpiContextScope(IntPtr previous) : IDisposable
    {
        public void Dispose()
        {
            try { SetThreadDpiAwarenessContext(previous); } catch { }
        }
    }

    private static readonly IntPtr DpiAwarenessContextPerMonitorV2 = new(-4);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    public void Dispose()
    {
        _idleTimer?.Dispose();
        _idleTimer = null;
#if WINDOWS
        try { DisposeCameraLockedAsync().GetAwaiter().GetResult(); } catch { }
#endif
        _camGate.Dispose();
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
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);
}
