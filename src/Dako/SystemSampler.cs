using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Windows.Devices.Power;

namespace Dako;

internal sealed record SystemReading(double? Cpu, double? Gpu, ulong UsedMemory, ulong TotalMemory, long DiskUsed, long DiskCapacity,
    double? DiskRead, double? DiskWrite, double? Receive, double? Send, long Received, long Sent, string? LocalIp,
    BatteryReading? Battery, IReadOnlyList<ProcessReading> Processes)
{
    internal double? MemoryPercent => TotalMemory > 0 ? UsedMemory * 100d / TotalMemory : null;
    internal double? DiskUsedPercent => DiskCapacity > 0 ? DiskUsed * 100d / DiskCapacity : null;
    internal long? DiskAvailable => DiskCapacity > 0 && DiskUsed >= 0 && DiskUsed <= DiskCapacity ? DiskCapacity - DiskUsed : null;
}

internal sealed record BatteryReading(int Charge, int? Health, string State, int? RateMilliwatts, int LifetimeSeconds,
    int? RemainingMilliwattHours = null, int? FullMilliwattHours = null);
internal sealed record ProcessReading(string Name, double Cpu, long Memory);

internal sealed class SystemSampler : IDisposable
{
    private PerformanceCounters? gpuCounters;
    private PerformanceCounters? diskCounters;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private long processTime;
    private long networkTime;
    private (ulong Idle, ulong Total)? cpuBaseline;
    private long receivedTotal;
    private long sentTotal;
    private Dictionary<string, (long Received, long Sent)> networkBefore = new();
    private Dictionary<string, (long Received, long Sent)> networkBuffer = new();
    private Dictionary<int, TimeSpan> processesBefore = new();
    private Dictionary<int, TimeSpan> processBuffer = new();
    private static readonly IComparer<ProcessReading> ProcessPriority = Comparer<ProcessReading>.Create((a, b) =>
    {
        int cpu = b.Cpu.CompareTo(a.Cpu);
        return cpu != 0 ? cpu : b.Memory.CompareTo(a.Memory);
    });


    internal SystemReading Read(MetricDemand demand, SystemReading previous)
    {
        var result = previous;
        if (demand.HasFlag(MetricDemand.Cpu))
        {
            double? cpu = null;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var total = kernel + user;
                if (cpuBaseline is { } prior)
                    cpu = CpuPercent(prior, (idle, total));
                cpuBaseline = (idle, total);
            }
            else
                cpuBaseline = null;
            result = result with { Cpu = cpu };
        }

        if (demand.HasFlag(MetricDemand.Memory))
        {
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            var available = GlobalMemoryStatusEx(ref memory) && memory.AvailablePhysical <= memory.TotalPhysical;
            result = result with { UsedMemory = available ? memory.TotalPhysical - memory.AvailablePhysical : 0,
                TotalMemory = available ? memory.TotalPhysical : 0 };
        }
        if (demand.HasFlag(MetricDemand.Drive))
        {
            var (used, capacity) = ReadSystemDrive();
            result = result with { DiskUsed = used, DiskCapacity = capacity };
        }
        if (demand.HasFlag(MetricDemand.Gpu))
            result = result with { Gpu = (gpuCounters ??= new PerformanceCounters(gpuEnabled: true)).Read().Gpu };
        if (demand.HasFlag(MetricDemand.DiskTraffic))
        {
            var (_, read, write) = (diskCounters ??= new PerformanceCounters(gpuEnabled: false)).Read();
            result = result with { DiskRead = read, DiskWrite = write };
        }
        if (demand.HasFlag(MetricDemand.Network))
        {
            var seconds = SecondsSince(ref networkTime);
            var (received, sent, localIp) = ReadNetwork();
            receivedTotal += received ?? 0;
            sentTotal += sent ?? 0;
            result = result with { Receive = received / seconds, Send = sent / seconds,
                Received = receivedTotal, Sent = sentTotal, LocalIp = localIp };
        }
        if (demand.HasFlag(MetricDemand.Battery))
            result = result with { Battery = ReadPower() };
        if (demand.HasFlag(MetricDemand.Processes))
            result = result with { Processes = ReadProcesses(SecondsSince(ref processTime)) };
        return result;
    }

    private double SecondsSince(ref long previous)
    {
        var time = elapsed.ElapsedTicks;
        var seconds = (double)(time - previous) / Stopwatch.Frequency;
        previous = time;
        return Math.Max(seconds, .001);
    }

    internal static double? CpuPercent((ulong Idle, ulong Total) previous, (ulong Idle, ulong Total) current)
    {
        if (current.Total <= previous.Total || current.Idle < previous.Idle)
            return null;
        var total = current.Total - previous.Total;
        var idle = current.Idle - previous.Idle;
        return idle <= total ? 100 * ((total - idle) / (double)total) : null;
    }

    private static (long Used, long Capacity) ReadSystemDrive()
    {
        try
        {
            if (Path.GetPathRoot(Environment.SystemDirectory) is not { } root)
                return default;
            var drive = new DriveInfo(root);
            var capacity = drive.TotalSize;
            return (Math.Clamp(capacity - drive.TotalFreeSpace, 0, capacity), capacity);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private (long? Received, long? Sent, string? LocalIp) ReadNetwork()
    {
        var current = networkBuffer;
        current.Clear();
        string? address = null;
        string? ipv6 = null;
        bool hasGateway = false;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            try
            {
                var stats = nic.GetIPStatistics();
                current[nic.Id] = (stats.BytesReceived, stats.BytesSent);

                var network = nic.GetIPProperties();
                ipv6 ??= network.UnicastAddresses.FirstOrDefault(item => item.Address.AddressFamily == AddressFamily.InterNetworkV6
                    && !item.Address.IsIPv6LinkLocal && !item.Address.IsIPv6Multicast)?.Address.ToString();
                var gateway = network.GatewayAddresses.Any(item => item.Address.AddressFamily == AddressFamily.InterNetwork);
                if (!hasGateway && (gateway || address is null) &&
                    network.UnicastAddresses.FirstOrDefault(item => item.Address.AddressFamily == AddressFamily.InterNetwork
                        && !item.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)) is { } ip)
                {
                    address = ip.Address.ToString();
                    hasGateway = gateway;
                }
            }
            catch (NetworkInformationException) { }
        }
        var (received, sent) = NetworkDelta(networkBefore, current);
        (networkBefore, networkBuffer) = (current, networkBefore);
        return (received, sent, address ?? ipv6);
    }

    internal static (long? Received, long? Sent) NetworkDelta(
        IReadOnlyDictionary<string, (long Received, long Sent)> previous,
        IReadOnlyDictionary<string, (long Received, long Sent)> current)
    {
        long? received = null, sent = null;
        foreach (var (id, counters) in current)
        {
            if (!previous.TryGetValue(id, out var last))
                continue;
            if (last.Received >= 0 && counters.Received >= last.Received)
                received = (received ?? 0) + (counters.Received - last.Received);
            if (last.Sent >= 0 && counters.Sent >= last.Sent)
                sent = (sent ?? 0) + (counters.Sent - last.Sent);
        }
        return (received, sent);
    }

    private IReadOnlyList<ProcessReading> ReadProcesses(double seconds)
    {
        processBuffer.Clear();
        var top = TopResults.Select(Enumerate(), 5, ProcessPriority);
        (processesBefore, processBuffer) = (processBuffer, processesBefore);
        return top;

        IEnumerable<ProcessReading> Enumerate()
        {
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    ProcessReading? reading = null;
                    try
                    {
                        var cpu = process.TotalProcessorTime;
                        processBuffer[process.Id] = cpu;
                        if (process.Id > 4 && processesBefore.TryGetValue(process.Id, out var prior) && cpu >= prior)
                        {
                            var load = (cpu - prior).TotalSeconds * 100 / seconds / Environment.ProcessorCount;
                            reading = new(process.ProcessName, load, process.WorkingSet64);
                        }
                    }
                    catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                    if (reading is not null)
                        yield return reading;
                }
            }
        }
    }

    private static BatteryReading? ReadPower()
    {
        if (!GetSystemPowerStatus(out var state) || (state.Flags & 128) != 0 || state.Percentage > 100)
            return null;
        int? health = null;
        int? rate = null;
        int? remaining = null;
        int? full = null;
        try
        {
            var report = Battery.AggregateBattery.GetReport();
            if (report.DesignCapacityInMilliwattHours is > 0 and var design && report.FullChargeCapacityInMilliwattHours is > 0 and var actual)
                health = (int)Math.Round(actual * 100d / design);
            rate = report.ChargeRateInMilliwatts;
            remaining = report.RemainingCapacityInMilliwattHours;
            full = report.FullChargeCapacityInMilliwattHours;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or COMException or InvalidOperationException) { }

        var plug = state.AC switch
        {
            0 => "On battery",
            1 => (state.Flags & 8) != 0 ? "Charging" : "Plugged in",
            _ => "Power source unknown"
        };
        return new(state.Percentage, health, plug, rate, state.Lifetime, remaining, full);
    }

    public void Dispose()
    {
        gpuCounters?.Dispose();
        diskCounters?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        internal uint Length, Load;
        internal ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual,
            AvailableVirtual, AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        internal byte AC, Flags, Percentage, Saving;
        internal int Lifetime, FullLifetime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus state);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
