using System;
using System.Collections.Generic;
using System.Linq;

namespace Dako;

[Flags]
internal enum MetricDemand
{
    None = 0, Cpu = 1, Gpu = 2, Memory = 4, Drive = 8, DiskTraffic = 16, Network = 32, Battery = 64, Processes = 128,
    Overview = Cpu | Gpu | Memory | Drive | DiskTraffic | Network | Battery
}

internal sealed class MetricsHub
{
    private static readonly (MetricDemand Kind, long Interval)[] Rates =
    [
        (MetricDemand.Cpu, 2000), (MetricDemand.Gpu, 2500), (MetricDemand.Memory, 2000),
        (MetricDemand.Drive, 10000), (MetricDemand.DiskTraffic, 2500), (MetricDemand.Network, 2000),
        (MetricDemand.Battery, 10000), (MetricDemand.Processes, 4000)
    ];
    private readonly Dictionary<MetricDemand, long> due = [];

    internal void SetDemand(MetricDemand demand, long now)
    {
        foreach (var (kind, _) in Rates)
        {
            if ((demand & kind) == 0)
                due.Remove(kind);
            else
                due.TryAdd(kind, now);
        }
    }

    internal long? Next => due.Count > 0 ? due.Values.Min() : null;

    internal MetricDemand TakeDue(long now)
    {
        var result = MetricDemand.None;
        foreach (var (kind, interval) in Rates)
        {
            if (!due.TryGetValue(kind, out long deadline) || now < deadline)
                continue;
            result |= kind;
            due[kind] = now + interval;
        }
        return result;
    }
}
