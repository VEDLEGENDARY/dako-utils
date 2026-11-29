using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Windows.Devices.Power;

namespace Dako;

internal sealed record SystemReading(double? Cpu, double? Gpu, ulong UsedMemory, ulong TotalMemory, long DiskUsed, long DiskCapacity,
    double? DiskRead, double? DiskWrite, double? Receive, double? Send, long Received, long Sent, string? LocalIp,
    BatteryReading? Battery, IReadOnlyList<ProcessReading> Processes);
internal sealed record BatteryReading(int Charge, int? Health, string State, int? RateMilliwatts, int LifetimeSeconds,
    int? RemainingMilliwattHours = null, int? FullMilliwattHours = null);
internal sealed record ProcessReading(string Name, double Cpu, long Memory);

internal sealed class SystemSampler : IDisposable
{
    private readonly PerformanceCounters counters = new();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private long sampleTime;
    private (ulong Idle, ulong Total)? cpuBaseline;
    private long receivedTotal;
    private long sentTotal;
    private Dictionary<string, (long Received, long Sent)> networkBefore = new();
    private Dictionary<int, TimeSpan> processesBefore = new();
    private int powerCounter;
    private BatteryReading? battery;

    internal SystemReading Read(bool processes)
    {
        var time = elapsed.ElapsedTicks;
        var seconds = (double)(time - sampleTime) / Stopwatch.Frequency;
        sampleTime = time;
        double? cpu = null;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user;
            if (cpuBaseline is { } previous)
                cpu = CpuPercent(previous, (idle, total));
            cpuBaseline = (idle, total);
        }
        else
            cpuBaseline = null;

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        var memoryAvailable = GlobalMemoryStatusEx(ref memory) && memory.AvailablePhysical <= memory.TotalPhysical;
        var (used, capacity) = ReadSystemDrive();
        var (gpu, diskRead, diskWrite) = counters.Read();

        var (received, sent, localIp) = ReadNetwork();
        receivedTotal += received ?? 0;
        sentTotal += sent ?? 0;
        if (powerCounter++ % 5 == 0)
            battery = ReadPower();
        var apps = processes ? ReadProcesses(seconds) : [];
        if (!processes)
            processesBefore.Clear();

        return new(cpu, gpu, memoryAvailable ? memory.TotalPhysical - memory.AvailablePhysical : 0,
            memoryAvailable ? memory.TotalPhysical : 0,
            used, capacity, diskRead, diskWrite, received / Math.Max(seconds, 0.001), sent / Math.Max(seconds, 0.001),
            receivedTotal, sentTotal, localIp, battery, apps);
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
        var current = new Dictionary<string, (long, long)>();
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
        networkBefore = current;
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
        var current = new Dictionary<int, TimeSpan>();
        var processes = new List<ProcessReading>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var cpu = process.TotalProcessorTime;
                    current[process.Id] = cpu;
                    if (process.Id > 4 && processesBefore.TryGetValue(process.Id, out var prior) && cpu >= prior)
                    {
                        var load = (cpu - prior).TotalSeconds * 100 / Math.Max(0.001, seconds) / Environment.ProcessorCount;
                        processes.Add(new(process.ProcessName, load, process.WorkingSet64));
                    }
                }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }

        processesBefore = current;
        return processes.OrderByDescending(item => item.Cpu).ThenByDescending(item => item.Memory).Take(5).ToArray();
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

    public void Dispose() => counters.Dispose();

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
