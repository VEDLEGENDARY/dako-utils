using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Dako;

internal enum SpeedPhase { Idle, Latency, Download, Upload, Done, Failed }

internal sealed class NetworkSpeedTest(HttpClient? transport = null, double sampleSeconds = 5,
    int downloadBytes = 90_000_000, int uploadBytes = 100_000_000) : IDisposable
{
    private readonly HttpClient client = transport ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    private CancellationTokenSource? operation;
    private bool disposed;
    internal SpeedPhase Phase { get; private set; }
    internal double? Latency { get; private set; }
    internal double? Download { get; private set; }
    internal double? Upload { get; private set; }
    internal bool Running => Phase is SpeedPhase.Latency or SpeedPhase.Download or SpeedPhase.Upload;
    internal event Action? Changed;
    internal event Action<double>? Throughput;

    internal async Task StartAsync()
    {
        if (disposed || Running) return;
        using var run = new CancellationTokenSource();
        operation = run;
        Latency = Download = Upload = null;
        SetPhase(SpeedPhase.Latency);
        try
        {
            double best = double.MaxValue;
            for (int index = 0; index < 5; index++)
            {
                var elapsed = Stopwatch.StartNew();
                using var request = Request(HttpMethod.Get, "/__down?bytes=0");
                using var response = await client.SendAsync(request, run.Token);
                response.EnsureSuccessStatusCode();
                best = Math.Min(best, elapsed.Elapsed.TotalMilliseconds);
            }
            run.Token.ThrowIfCancellationRequested();
            Latency = best;
            SetPhase(SpeedPhase.Download);
            Download = await TransferAsync(false, run.Token);
            run.Token.ThrowIfCancellationRequested();
            SetPhase(SpeedPhase.Upload);
            Upload = await TransferAsync(true, run.Token);
            run.Token.ThrowIfCancellationRequested();
            SetPhase(SpeedPhase.Done);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException)
        {
            if (operation == run) SetPhase(SpeedPhase.Failed);
        }
        finally { if (operation == run) operation = null; }
    }

    internal void Cancel()
    {
        var current = operation;
        operation = null;
        current?.Cancel();
        SetPhase(SpeedPhase.Idle);
    }

    private async Task<double> TransferAsync(bool upload, CancellationToken cancellation)
    {
        using var box = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        box.CancelAfter(TimeSpan.FromSeconds(sampleSeconds));
        long bytes = 0;
        long last = 0, lastBytes = 0;
        var elapsed = Stopwatch.StartNew();
        var buffer = upload ? [] : new byte[128 * 1024];
        void Sample(int count)
        {
            bytes += count;
            long now = elapsed.ElapsedTicks;
            if (now - last < Stopwatch.Frequency / 12 || box.IsCancellationRequested) return;
            double rate = (bytes - lastBytes) * 8d * Stopwatch.Frequency / (now - last) / 1_000_000;
            last = now;
            lastBytes = bytes;
            Throughput?.Invoke(rate);
        }
        try
        {
            do
            {
                using var request = Request(upload ? HttpMethod.Post : HttpMethod.Get,
                    upload ? "/__up" : $"/__down?bytes={downloadBytes}");
                if (upload) request.Content = new ZeroBody(uploadBytes, Sample);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, box.Token);
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync(box.Token);
                int count;
                long chunk = 0;
                while ((count = await stream.ReadAsync(buffer, box.Token)) != 0)
                {
                    if (!upload) { Sample(count); chunk += count; }
                }
                if (!upload && chunk == 0) throw new IOException("The speed test returned an empty download.");
            } while (!upload && !box.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (box.IsCancellationRequested && !cancellation.IsCancellationRequested) { }
        cancellation.ThrowIfCancellationRequested();
        return bytes * 8d / Math.Max(.001, elapsed.Elapsed.TotalSeconds) / 1_000_000;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, "https://speed.cloudflare.com" + path);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return request;
    }

    private void SetPhase(SpeedPhase phase) { Phase = phase; Changed?.Invoke(); }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Cancel();
        if (transport is null) client.Dispose();
    }

    private sealed class ZeroBody : HttpContent
    {
        private readonly int length;
        private readonly Action<int> sent;
        internal ZeroBody(int length, Action<int> sent)
        {
            this.length = length;
            this.sent = sent;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }
        protected override bool TryComputeLength(out long value) { value = length; return true; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => WriteAsync(stream, CancellationToken.None);
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellation)
            => WriteAsync(stream, cancellation);
        private async Task WriteAsync(Stream stream, CancellationToken cancellation)
        {
            var zeros = new byte[Math.Min(length, 128 * 1024)];
            for (int offset = 0; offset < length;)
            {
                int count = Math.Min(zeros.Length, length - offset);
                await stream.WriteAsync(zeros.AsMemory(0, count), cancellation);
                sent(count);
                offset += count;
            }
        }
    }
}
