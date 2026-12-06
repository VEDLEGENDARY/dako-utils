using System;
using System.IO;
using System.Windows.Threading;
using Ical.Net;

namespace Dako;

internal static class CalendarStore
{
    private static readonly object Gate = new();
    private static readonly LruCache<(string Path, DateTime Written, long Length, long Version), CalendarCollection> Documents = new(3);
    private static readonly object RevisionGate = new();
    private static readonly LruCache<string, FileRevision> Revisions = new(32, StringComparer.OrdinalIgnoreCase);
    private static long lastVersion;

    private sealed class FileRevision(long version)
    {
        internal long Version { get; set; } = version;
    }

    internal static long Version(string fullPath)
    {
        lock (RevisionGate)
            return Revisions.GetOrAdd(fullPath, _ => new FileRevision(++lastVersion)).Version;
    }

    private static void Invalidate(string fullPath)
    {
        lock (RevisionGate)
            Revisions.GetOrAdd(fullPath, _ => new FileRevision(0)).Version = ++lastVersion;
    }

    internal static T Read<T>(string path, Func<CalendarCollection, T> read)
    {
        var full = Path.GetFullPath(path);
        var info = new FileInfo(full);
        if (info.Length > 8 * 1024 * 1024)
            throw new IslandCalendarTooLargeException();
        var stamp = (full, info.LastWriteTimeUtc, info.Length, Version(full));
        lock (Gate)
            return read(Documents.GetOrAdd(stamp, static item =>
            {
                using var file = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length > 8 * 1024 * 1024)
                    throw new IslandCalendarTooLargeException();
                return CalendarCollection.Load(file);
            }));
    }

    internal static IDisposable? Watch(string? path, Dispatcher ui, Action changed)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            var full = Path.GetFullPath(path);
            var watch = new DebouncedFileWatch(ui, TimeSpan.FromMilliseconds(200), changed, restartDelay: true,
                priority: DispatcherPriority.Normal, invalidate: () => Invalidate(full));
            if (watch.Watch(Path.GetDirectoryName(full)!, args =>
                args.FullPath.Equals(full, StringComparison.OrdinalIgnoreCase) ||
                args is RenamedEventArgs renamed && renamed.OldFullPath.Equals(full, StringComparison.OrdinalIgnoreCase)))
                return watch;
            watch.Dispose();
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SettingsStore.Log(error);
            return null;
        }
    }
}
