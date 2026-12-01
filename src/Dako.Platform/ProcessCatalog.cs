using System.ComponentModel;
using System.Diagnostics;

namespace Dako;

internal sealed class ProcessCatalog
{
    private static readonly ProcessCatalog Shared = new();
    private readonly object gate = new();
    private readonly LruCache<(uint Id, long Started), string?> paths = new(256);

    internal static string? Executable(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return Shared.GetOrRead(processId, process.StartTime.ToUniversalTime().Ticks, _ => ReadExecutable(process));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    internal string? GetOrRead(uint processId, long startTicks, Func<(uint Id, long Started), string?> read)
    {
        lock (gate)
            return paths.GetOrAdd((processId, startTicks), read);
    }

    private static string? ReadExecutable(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception) { return null; }
    }
}
