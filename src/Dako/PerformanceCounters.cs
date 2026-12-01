using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed class PerformanceCounters : IDisposable
{
    private readonly IntPtr query;
    private readonly IntPtr gpu;
    private readonly IntPtr diskRead;
    private readonly IntPtr diskWrite;

    private IntPtr gpuBuffer;
    private uint bufferCapacity;
    private readonly Dictionary<string, double> engines = new(StringComparer.OrdinalIgnoreCase);
    private readonly LruCache<string, string> engineNames = new(2048, StringComparer.OrdinalIgnoreCase);

    internal PerformanceCounters(bool gpuEnabled)
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0)
            return;
        if (gpuEnabled)
            gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
        else
        {
            diskRead = Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
            diskWrite = Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        }
        PdhCollectQueryData(query);
    }

    internal (double? Gpu, double? Read, double? Write) Read()
    {
        if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0)
            return (null, null, null);
        return (GpuUse(), ReadValue(diskRead), ReadValue(diskWrite));
    }

    private IntPtr Add(string path) =>
        PdhAddEnglishCounter(query, path, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;

    private static double? ReadValue(IntPtr counter) =>
        counter != IntPtr.Zero && PdhGetFormattedCounterValue(counter, 0x200, IntPtr.Zero, out var value) == 0
            && value.Status <= 1 && double.IsFinite(value.DoubleValue) ? Math.Max(0, value.DoubleValue) : null;

    private double? GpuUse()
    {
        if (gpu == IntPtr.Zero)
            return null;
        uint size = 0;
        if (PdhGetFormattedCounterArray(gpu, 0x200, ref size, out _, IntPtr.Zero) != 0x800007D2
            || size == 0 || size > 32 * 1024 * 1024)
            return null;

        if (size > bufferCapacity)
        {
            gpuBuffer = gpuBuffer == IntPtr.Zero ? Marshal.AllocHGlobal((int)size) :
                Marshal.ReAllocHGlobal(gpuBuffer, (IntPtr)size);
            bufferCapacity = size;
        }
        {
            var allocated = size;
            if (PdhGetFormattedCounterArray(gpu, 0x200, ref size, out var count, gpuBuffer) != 0)
                return null;
            var stride = Marshal.SizeOf<CounterItem>();
            if (count > allocated / stride)
                return null;
            engines.Clear();
            var maximum = 0d;
            for (var index = 0; index < count; index++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(gpuBuffer + index * stride);
                if (item.Value.Status > 1 || !double.IsFinite(item.Value.DoubleValue))
                    continue;
                var name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                var engine = engineNames.GetOrAdd(name, static instance =>
                {
                    var start = instance.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
                    return start >= 0 ? instance[start..] : instance;
                });
                var value = engines.GetValueOrDefault(engine) + Math.Max(0, item.Value.DoubleValue);
                engines[engine] = value;
                maximum = Math.Max(maximum, value);
            }
            return engines.Count == 0 ? null : Math.Min(100, maximum);
        }
    }

    public void Dispose()
    {
        if (gpuBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(gpuBuffer);
            gpuBuffer = IntPtr.Zero;
            bufferCapacity = 0;
        }
        if (query != IntPtr.Zero)
            PdhCloseQuery(query);
    }

    [StructLayout(LayoutKind.Sequential)] private struct CounterValue { internal uint Status; internal double DoubleValue; }
    [StructLayout(LayoutKind.Sequential)] private struct CounterItem { internal IntPtr Name; internal CounterValue Value; }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? path, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bytes, out uint count, IntPtr items);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
}
