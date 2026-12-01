using System;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace Dako;

internal sealed class LoopbackSpectrum : IDisposable
{
    private const int Power = 10;
    private const int Windows = 1 << Power;
    private static readonly int[] BandEdges = [40, 115, 260, 550, 1300, 3200, 6500, 14_000];
    private static readonly Guid FloatFormat = new("00000003-0000-0010-8000-00aa00389b71");
    private readonly WasapiLoopbackCapture input;
    private readonly Complex[] frame = new Complex[Windows];
    private readonly float[] coefficients = new float[Windows];
    private readonly Action<float[]> publish;
    private readonly int bytesPerSample;
    private readonly bool floatSamples;
    private long lastPublished;
    private int written;
    private volatile bool disposed;

    internal LoopbackSpectrum(MMDevice device, Action<float[]> publish)
    {
        this.publish = publish;
        input = new WasapiLoopbackCapture(device);
        var format = input.WaveFormat;
        bytesPerSample = format.BitsPerSample / 8;
        floatSamples = format.Encoding == WaveFormatEncoding.IeeeFloat ||
            format is WaveFormatExtensible extension && extension.SubFormat == FloatFormat;
        for (int index = 0; index < coefficients.Length; index++)
            coefficients[index] = (float)FastFourierTransform.HannWindow(index, Windows);
        input.DataAvailable += Read;
        try { input.StartRecording(); }
        catch { input.Dispose(); throw; }
    }

    private void Read(object? sender, WaveInEventArgs args)
    {
        var format = input.WaveFormat;
        if (disposed || format.BlockAlign == 0 || bytesPerSample is < 2 or > 4)
            return;
        for (int sample = 0; sample + format.BlockAlign <= args.BytesRecorded; sample += format.BlockAlign)
        {
            float total = 0;
            for (int channel = 0; channel < format.Channels; channel++)
            {
                int index = sample + channel * bytesPerSample;
                total += bytesPerSample switch
                {
                    2 => BitConverter.ToInt16(args.Buffer, index) / 32768f,
                    3 => ((args.Buffer[index] << 8) | (args.Buffer[index + 1] << 16) |
                        (args.Buffer[index + 2] << 24)) / 2147483648f,
                    4 when floatSamples => BitConverter.ToSingle(args.Buffer, index),
                    4 => BitConverter.ToInt32(args.Buffer, index) / 2147483648f,
                    _ => 0
                };
            }
            frame[written] = new Complex { X = total * coefficients[written] / format.Channels };
            if (++written == Windows)
            {
                written = 0;
                var tick = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(lastPublished, tick) >= TimeSpan.FromMilliseconds(50))
                {
                    lastPublished = tick;
                    Publish(format.SampleRate);
                }
            }
        }
    }

    private void Publish(int sampleRate)
    {
        FastFourierTransform.FFT(true, Power, frame);
        var result = new float[BandEdges.Length - 1];
        for (int band = 0; band < result.Length; band++)
        {
            int first = Math.Clamp(BandEdges[band] * Windows / sampleRate, 1, Windows / 2 - 1);
            int end = Math.Clamp(BandEdges[band + 1] * Windows / sampleRate, first + 1, Windows / 2);
            double peak = 0;
            for (int index = first; index < end; index++)
                peak = Math.Max(peak, Math.Sqrt(frame[index].X * frame[index].X + frame[index].Y * frame[index].Y));
            result[band] = (float)Math.Clamp((20 * Math.Log10(Math.Max(peak * 4, 1e-6)) + 57) / 57, 0, 1);
        }
        if (!disposed) publish(result);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        input.DataAvailable -= Read;
        input.Dispose();
    }
}
