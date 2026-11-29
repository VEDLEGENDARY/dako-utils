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

    internal event Action<int>? Failed;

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
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        var status = await opened.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success)
            throw new InvalidOperationException("Camera preview could not start.");
    }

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
        var bytes = new Windows.Storage.Streams.Buffer(checked((uint)(stride * height)));
        bytes.Length = bytes.Capacity;
        bitmap.CopyToBuffer(bytes);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes.ToArray(), stride);
        lastFrameTime = timestamp;
        return image;
    }

    public void Dispose()
    {
        var currentReader = reader;
        var currentCapture = capture;
        reader = null;
        capture = null;
        lastFrameTime = null;
        try { currentReader?.Dispose(); }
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
