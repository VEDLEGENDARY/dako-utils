using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Dako;

internal sealed record RecordingRange(TimeSpan Start, TimeSpan? End)
{
    internal bool IsTrimmed => Start > TimeSpan.Zero || End is not null;

    internal string GifTrim()
    {
        var trim = $"trim=start={Seconds(Start)}";
        if (End is { } end)
            trim += $":end={Seconds(end)}";
        return trim + ",setpts=PTS-STARTPTS";
    }

    internal static string Seconds(TimeSpan duration) =>
        duration.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture);
}

internal sealed record RecordingBlurRegion(int Left, int Top, int Width, int Height)
{
    internal bool Valid => Left is >= 0 and < 100 && Top is >= 0 and < 100 &&
        Width > 0 && Width <= 100 - Left && Height > 0 && Height <= 100 - Top;

    internal string Filter()
    {
        if (!Valid)
            throw new ArgumentException("The blur region must fit inside the video.");
        var width = FormattableString.Invariant($"2*(ceil(iw*{Left + Width}/200)-floor(iw*{Left}/200))");
        var height = FormattableString.Invariant($"2*(ceil(ih*{Top + Height}/200)-floor(ih*{Top}/200))");
        var crop = FormattableString.Invariant($"crop={width}:{height}:2*floor(iw*{Left}/200):2*floor(ih*{Top}/200)");
        var overlay = FormattableString.Invariant($"overlay=x=2*floor(main_w*{Left}/200):y=2*floor(main_h*{Top}/200)");
        return $"split[original][soft];[soft]gblur=sigma=8,{crop}[region];[original][region]{overlay}";
    }
}

internal sealed record RecordingExportOptions(int ZoomPercent = 100, bool Blur = false, bool Grayscale = false,
    bool IncludeSystemAudio = true, bool IncludeMicrophone = true, int GifFramesPerSecond = 12,
    RecordingBlurRegion? BlurRegion = null, bool ClickZoom = false)
{
    internal string VideoFilter(bool gif, string? clickZoom = null, RecordingRange? range = null)
    {
        var filters = new List<string>();
        if (ClickZoom && clickZoom is not null)
            filters.Add(clickZoom);
        else if (ZoomPercent > 100)
        {
            var zoom = ZoomPercent.ToString(CultureInfo.InvariantCulture);
            filters.Add($"crop=trunc(iw*100/{zoom}/2)*2:trunc(ih*100/{zoom}/2)*2");
            filters.Add($"scale=trunc(iw*{zoom}/100/2)*2:trunc(ih*{zoom}/100/2)*2");
        }
        if (Blur)
            filters.Add("gblur=sigma=5");
        else if (BlurRegion is not null)
            filters.Add(BlurRegion.Filter());
        if (Grayscale)
            filters.Add("hue=s=0");
        if (gif)
        {
            if (range?.IsTrimmed == true)
                filters.Add(range.GifTrim());
            filters.Add($"fps={GifFramesPerSecond},scale='min(960,iw)':-1:flags=lanczos,split[a][b];[a]palettegen[p];[b][p]paletteuse");
        }
        return string.Join(',', filters);
    }
}

internal sealed class DesktopRecording : IDisposable
{
    private readonly string work = Path.Combine(Path.GetTempPath(), "Dako-recording-" + Guid.NewGuid().ToString("N"));
    private readonly List<AudioTrack> tracks = [];
    private readonly Process video;
    private readonly Task<string> errors;
    private readonly Stopwatch videoClock = new();
    private readonly RecordingClickZoom? clickZoom;
    private IDisposable? pointerSubscription;
    private bool complete;
    private bool disposed;
    private string VideoPath => Path.Combine(work, "video.mp4");
    internal string? AudioWarning { get; private set; }
    internal AudioTrack? MicrophoneTrack { get; private set; }
    internal TimeSpan Elapsed => videoClock.Elapsed;

    internal DesktopRecording(Rectangle area, bool systemAudio, bool microphone, InputHookService? zoomInput = null,
        string[]? hardware = null)
    {
        Directory.CreateDirectory(work);
        try
        {
            var args = new[] { "-hide_banner", "-loglevel", "error", "-f", "gdigrab", "-framerate", "30",
                "-offset_x", area.X.ToString(CultureInfo.InvariantCulture), "-offset_y", area.Y.ToString(CultureInfo.InvariantCulture),
                "-video_size", $"{area.Width}x{area.Height}", "-i", "desktop",
                "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2", "-pix_fmt", "yuv420p",
                "-c:v", "libx264", "-preset", "ultrafast", "-crf", "22", VideoPath };
            if (hardware is not null)
                args = [.. hardware, VideoPath];
            video = Process.Start(Ffmpeg.StartInfo(args, input: true)) ?? throw new InvalidOperationException("Screen recorder did not start.");
            videoClock.Start();
            errors = video.StandardError.ReadToEndAsync();
            if (zoomInput is not null)
            {
                clickZoom = new(area);
                pointerSubscription = zoomInput.Subscribe(null, input =>
                {
                    if (input.Message == 0x201 && (input.Flags & 1) == 0)
                        clickZoom.Add(videoClock.ElapsedMilliseconds, System.Windows.Forms.Cursor.Position);
                    return false;
                }, mouseMoves: false);
            }
            if (systemAudio)
                tracks.Add(new(new WasapiLoopbackCapture(), Path.Combine(work, "system.wav"), "System audio"));
            if (microphone)
            {
                MicrophoneTrack = new(new WasapiCapture(), Path.Combine(work, "microphone.wav"), "Microphone", meter: true);
                tracks.Add(MicrophoneTrack);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal async Task FinishAsync()
    {
        ThrowIfDisposed();
        if (complete)
            return;

        StopClickTracking();
        foreach (var track in tracks)
            track.Stop();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        if (!video.HasExited)
        {
            try
            {
                await video.StandardInput.WriteLineAsync("q".AsMemory(), timeout.Token);
                await video.StandardInput.FlushAsync(timeout.Token);
            }
            catch (IOException) when (video.HasExited) { }
        }

        await Task.WhenAll(video.WaitForExitAsync(timeout.Token),
            Task.WhenAll(tracks.Select(track => track.Stopped)).WaitAsync(timeout.Token));
        if (video.ExitCode != 0 || !File.Exists(VideoPath))
            throw new InvalidOperationException((await errors).Trim() is { Length: > 0 } message ? message : "FFmpeg could not capture the selected area.");
        foreach (var track in tracks)
            if (track.Stopped.Result is { } error)
                SettingsStore.Log(error);
        var unavailable = tracks.Where(track => !track.Usable).Select(track => track.Name).ToArray();
        if (unavailable.Length > 0)
            AudioWarning = $"Unavailable audio: {string.Join(", ", unavailable)}.";
        complete = true;
    }

    internal async Task<bool> IsRunningAsync(CancellationToken cancellation)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(250), cancellation);
        return !video.HasExited;
    }

    internal async Task ExportAsync(string destination, CancellationToken cancel, RecordingRange? range = null, RecordingExportOptions? options = null)
    {
        ThrowIfDisposed();
        if (!complete)
            throw new InvalidOperationException("Stop recording before exporting.");
        var gif = string.Equals(Path.GetExtension(destination), ".gif", StringComparison.OrdinalIgnoreCase);
        options ??= new();
        var tmp = Path.Combine(Path.GetDirectoryName(destination)!, "." + Guid.NewGuid().ToString("N") + (gif ? ".gif" : ".mp4"));
        try
        {
            var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-abort_on", "empty_output_stream", "-i", VideoPath };
            var filter = options.VideoFilter(gif, options.ClickZoom ? clickZoom?.Filter() : null, range);
            if (gif)
                arguments.Add("-an");
            else
                AddMp4Options(arguments, range?.IsTrimmed == true || filter.Length > 0, options);
            if (filter.Length > 0)
                arguments.AddRange(["-vf", filter]);
            if (!gif && range is not null)
            {
                if (range.Start > TimeSpan.Zero)
                    arguments.AddRange(["-ss", RecordingRange.Seconds(range.Start)]);
                if (range.End is { } end)
                    arguments.AddRange(["-t", RecordingRange.Seconds(end - range.Start)]);
            }
            arguments.Add(tmp);
            await Ffmpeg.Run(arguments, cancel);
            cancel.ThrowIfCancellationRequested();
            if (disposed)
                return;
            File.Move(tmp, destination, overwrite: true);
        }
        finally { File.Delete(tmp); }
    }

    private void AddMp4Options(List<string> arguments, bool reencode, RecordingExportOptions options)
    {
        var sources = tracks.Where(track => (track.Name == "Microphone" ? options.IncludeMicrophone : options.IncludeSystemAudio) &&
            track.Usable && File.Exists(track.Path)).ToArray();
        foreach (var track in sources)
            arguments.AddRange(["-i", track.Path]);
        arguments.AddRange(["-map", "0:v", "-c:v", reencode ? "libx264" : "copy"]);
        if (reencode)
            arguments.AddRange(["-preset", "fast", "-crf", "18"]);
        for (var i = 0; i < sources.Length; i++)
            arguments.AddRange(["-map", $"{i + 1}:a", $"-metadata:s:a:{i}", $"title={sources[i].Name}"]);
        if (sources.Length > 0)
            arguments.AddRange(["-c:a", "aac", "-af", "apad", "-shortest"]);
        arguments.AddRange(["-movflags", "+faststart"]);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        StopClickTracking();
        foreach (var track in tracks)
            track.Dispose();
        if (video is not null)
        {
            if (!video.HasExited)
            {
                try
                {
                    video.StandardInput.WriteLine("q");
                    video.StandardInput.Flush();
                }
                catch (IOException) { }
                if (!video.WaitForExit(2500))
                {
                    video.Kill(true);
                    video.WaitForExit(1000);
                }
            }
            video.Dispose();
        }
        foreach (var path in Directory.EnumerateFiles(work))
        {
            try { File.Delete(path); }
            catch (IOException error) { SettingsStore.Log(error); }
        }
        try { Directory.Delete(work); }
        catch (IOException error) { SettingsStore.Log(error); }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    private void StopClickTracking()
    {
        pointerSubscription?.Dispose();
        pointerSubscription = null;
        videoClock.Stop();
    }

    internal sealed class AudioTrack : IDisposable
    {
        private readonly IWaveIn capture;
        private readonly WaveFileWriter writer;
        private readonly TaskCompletionSource<Exception?> stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool stopping;
        private int writerClosed;
        private bool hasData;
        private float peak;
        private long lastMeterAt;
        internal float Peak => Stopwatch.GetElapsedTime(Interlocked.Read(ref lastMeterAt)) < TimeSpan.FromSeconds(.3) ? Volatile.Read(ref peak) : 0;

        internal string Path { get; }
        internal string Name { get; }
        internal Task<Exception?> Stopped => stopped.Task;
        internal bool Usable => Stopped.IsCompletedSuccessfully && Stopped.Result is null && hasData;

        internal AudioTrack(IWaveIn capture, string file, string name, bool meter = false)
        {
            this.capture = capture;
            Path = file;
            Name = name;
            try
            {
                writer = new WaveFileWriter(file, capture.WaveFormat);
                capture.DataAvailable += (_, args) =>
                {
                    if (args.BytesRecorded <= 0)
                        return;
                    writer.Write(args.Buffer, 0, args.BytesRecorded);
                    if (meter)
                    {
                        Volatile.Write(ref peak, ReadPeak(args.Buffer.AsSpan(0, args.BytesRecorded), capture.WaveFormat));
                        Interlocked.Exchange(ref lastMeterAt, Stopwatch.GetTimestamp());
                    }
                    hasData = true;
                };
                capture.RecordingStopped += (_, args) =>
                {
                    var error = args.Exception;
                    try { CloseWriter(); }
                    catch (Exception closeError) { error ??= closeError; }
                    stopped.TrySetResult(error);
                };
                capture.StartRecording();
            }
            catch
            {
                writer?.Dispose();
                capture.Dispose();
                throw;
            }
        }

        private static float ReadPeak(ReadOnlySpan<byte> sample, WaveFormat format)
        {
            int bytes = format.BitsPerSample / 8;
            if (bytes < 2 || bytes > 4) return 0;
            bool floating = format.Encoding == WaveFormatEncoding.IeeeFloat ||
                format is WaveFormatExtensible extensible && extensible.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
            float peak = 0;
            for (int offset = 0; offset <= sample.Length - bytes; offset += bytes)
            {
                var value = sample[offset..];
                float level = bytes switch
                {
                    2 => BitConverter.ToInt16(value) / 32768f,
                    3 => ((value[0] << 8) | (value[1] << 16) | (value[2] << 24)) / 2147483648f,
                    4 when floating => BitConverter.ToSingle(value),
                    4 => BitConverter.ToInt32(value) / 2147483648f,
                    _ => 0
                };
                if (float.IsFinite(level)) peak = Math.Max(peak, Math.Abs(level));
            }
            return Math.Min(peak, 1);
        }

        internal void Stop()
        {
            if (stopping)
                return;
            stopping = true;
            capture.StopRecording();
        }

        public void Dispose()
        {
            try
            {
                Stop();
                capture.Dispose();
            }
            finally { CloseWriter(); }
        }

        private void CloseWriter()
        {
            if (Interlocked.Exchange(ref writerClosed, 1) == 0)
                writer.Dispose();
        }
    }
}
