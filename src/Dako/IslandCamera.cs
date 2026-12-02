using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Dako;

internal sealed class IslandCamera : IDisposable
{
    private MediaCapture? capture;
    private MediaFrameReader? reader;
    private TimeSpan? lastFrameTime;
    private WriteableBitmap? preview;
    private Windows.Storage.Streams.Buffer? frameBuffer;
    private byte[]? pixels;

    internal event Action<int>? Failed;
    internal event Action? FrameAvailable;

    internal static async Task<IslandCameraDevice[]> DevicesAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return devices.Where(device => device.IsEnabled)
            .Select(device => new IslandCameraDevice(device.Name, device.Id))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal async Task StartAsync(string? deviceId = null)
    {
        var source = new MediaCapture();
        capture = source;
        source.Failed += CaptureFailed;
        var settings = new MediaCaptureInitializationSettings
        {
            StreamingCaptureMode = StreamingCaptureMode.Video,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            SharingMode = MediaCaptureSharingMode.SharedReadOnly
        };
        if (deviceId is not null)
            settings.VideoDeviceId = deviceId;
        await source.InitializeAsync(settings);
        if (capture != source)
            return;
        var color = source.FrameSources.Values
            .Where(candidate => candidate.Info.SourceKind == MediaFrameSourceKind.Color)
            .OrderByDescending(candidate => candidate.Info.MediaStreamType == MediaStreamType.VideoPreview)
            .FirstOrDefault() ?? throw new InvalidOperationException("No camera video source was found.");
        var opened = await source.CreateFrameReaderAsync(color, MediaEncodingSubtypes.Bgra8,
            new BitmapSize { Width = 320, Height = 180 });
        if (capture != source)
        {
            opened.Dispose();
            return;
        }

        reader = opened;
        opened.FrameArrived += FrameArrived;
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        var status = await opened.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success)
            throw new InvalidOperationException("Camera preview could not start.");
    }

    private void FrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args) => FrameAvailable?.Invoke();

    private void CaptureFailed(MediaCapture sender, MediaCaptureFailedEventArgs args) =>
        Failed?.Invoke(unchecked((int)args.Code));

    internal BitmapSource? LatestFrame()
    {
        using var frame = reader?.TryAcquireLatestFrame();
        var timestamp = frame?.SystemRelativeTime;
        if (timestamp.HasValue && timestamp == lastFrameTime)
            return null;
        using var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
        if (bitmap is null)
            return null;

        var width = bitmap.PixelWidth;
        var height = bitmap.PixelHeight;
        var stride = checked(width * 4);
        if (preview is null || preview.PixelWidth != width || preview.PixelHeight != height)
        {
            preview = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            pixels = new byte[checked(stride * height)];
            frameBuffer = new Windows.Storage.Streams.Buffer((uint)pixels.Length);
            frameBuffer.Length = frameBuffer.Capacity;
        }
        bitmap.CopyToBuffer(frameBuffer);
        frameBuffer!.CopyTo(0, pixels, 0, pixels!.Length);
        preview.WritePixels(new System.Windows.Int32Rect(0, 0, width, height), pixels, stride, 0);
        lastFrameTime = timestamp;
        return preview;
    }

    public void Dispose()
    {
        var currentReader = reader;
        var currentCapture = capture;
        reader = null;
        capture = null;
        lastFrameTime = null;
        preview = null;
        frameBuffer = null;
        pixels = null;
        try
        {
            if (currentReader is not null)
            {
                currentReader.FrameArrived -= FrameArrived;
                currentReader.Dispose();
            }
        }
        finally
        {
            if (currentCapture is not null)
            {
                try { currentCapture.Failed -= CaptureFailed; }
                finally { currentCapture.Dispose(); }
            }
        }
    }
}

internal sealed record IslandCameraDevice(string Name, string? Id);
