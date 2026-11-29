using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed record ListeningPort(string Protocol, string Address, int Port, int Pid, string ProcessName, DateTime? StartedUtc = null)
{
    public string Endpoint => Address.Contains(':') ? $"[{Address.Trim('[', ']')}]:{Port}" : $"{Address}:{Port}";
    public string Label => $"{Protocol,-4}   {Endpoint}   ·   {ProcessName} ({Pid})";
}

internal static class PortTable
{
    internal static IReadOnlyList<ListeningPort> Read()
    {
        var result = new List<ListeningPort>();
        var processes = new Dictionary<int, (string Name, DateTime? StartedUtc)>();
        Load(tcp: true, ipv6: false);
        Load(tcp: true, ipv6: true);
        Load(tcp: false, ipv6: false);
        Load(tcp: false, ipv6: true);
        return result.OrderBy(item => item.Port).ThenBy(item => item.Protocol).ThenBy(item => item.Address).ToArray();

        void Load(bool tcp, bool ipv6)
        {
            uint size = 0;
            var family = ipv6 ? 23u : 2u;
            uint Query(IntPtr data, ref uint bytes) => tcp
                ? GetExtendedTcpTable(data, ref bytes, false, family, 3, 0)
                : GetExtendedUdpTable(data, ref bytes, false, family, 1, 0);
            if (Query(IntPtr.Zero, ref size) != 122)
                return;
            for (var attempt = 0; attempt < 3 && size is >= 4 and <= 32 * 1024 * 1024; attempt++)
            {
                var block = Marshal.AllocHGlobal((int)size);
                try
                {
                    var status = Query(block, ref size);
                    if (status == 122)
                        continue;
                    if (status != 0)
                        return;
                    var stride = ipv6 ? (tcp ? 56 : 28) : (tcp ? 24 : 12);
                    var count = Math.Clamp(Marshal.ReadInt32(block), 0, ((int)size - 4) / stride);
                    for (var index = 0; index < count; index++)
                    {
                        var row = block + 4 + index * stride;
                        var addressOffset = tcp && !ipv6 ? 4 : 0;
                        var portOffset = ipv6 ? 20 : addressOffset + 4;
                        var pidOffset = ipv6 ? (tcp ? 52 : 24) : (tcp ? 20 : 8);
                        var pid = Marshal.ReadInt32(row, pidOffset);
                        var port = (ushort)IPAddress.NetworkToHostOrder(Marshal.ReadInt16(row, portOffset));
                        var address = new byte[ipv6 ? 16 : 4];
                        Marshal.Copy(row + addressOffset, address, 0, address.Length);
                        var ip = ipv6 ? new IPAddress(address, (uint)Marshal.ReadInt32(row, 16)) : new IPAddress(address);
                        if (!processes.TryGetValue(pid, out var identity))
                        {
                            identity = GetIdentity(pid);
                            processes.Add(pid, identity);
                        }
                        result.Add(new(tcp ? "TCP" : "UDP", ip.ToString(), port, pid, identity.Name, identity.StartedUtc));
                    }
                    return;
                }
                finally { Marshal.FreeHGlobal(block); }
            }
        }
    }

    private static (string Name, DateTime? StartedUtc) GetIdentity(int pid)
    {
        var name = "Unknown";
        try
        {
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName;
            return (name, process.StartTime.ToUniversalTime());
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (name, null);
        }
    }

    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref uint bytes,
        [MarshalAs(UnmanagedType.Bool)] bool sort, uint family, uint tableClass, uint reserved);
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedUdpTable(IntPtr table, ref uint bytes,
        [MarshalAs(UnmanagedType.Bool)] bool sort, uint family, uint tableClass, uint reserved);
}
