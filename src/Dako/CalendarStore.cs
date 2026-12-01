using System;
using System.IO;
using System.Threading;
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
            return Directory.Exists(Path.GetDirectoryName(full)) ? new FileWatch(full, ui, changed) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SettingsStore.Log(error);
            return null;
        }
    }

    private sealed class FileWatch : IDisposable
    {
        private readonly FileSystemWatcher watcher;
        private readonly Dispatcher ui;
        private readonly Action changed;
        private readonly string path;
        private int queued;
        private bool disposed;
        private IDisposable? debounce;

        internal FileWatch(string path, Dispatcher ui, Action changed)
        {
            this.path = path;
            this.ui = ui;
            this.changed = changed;
            watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Changed += FileChanged;
            watcher.Created += FileChanged;
            watcher.Deleted += FileChanged;
            watcher.Renamed += FileRenamed;
            watcher.Error += (_, _) => Queue();
            try { watcher.EnableRaisingEvents = true; }
            catch { watcher.Dispose(); throw; }
        }

        private void FileChanged(object sender, FileSystemEventArgs args)
        {
            if (args.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase)) Queue();
        }
        private void FileRenamed(object sender, RenamedEventArgs args)
        {
            if (args.OldFullPath.Equals(path, StringComparison.OrdinalIgnoreCase)) Queue();
            else FileChanged(sender, args);
        }
        private void Queue()
        {
            Invalidate(path);
            if (Interlocked.Exchange(ref queued, 1) != 0) return;
            ui.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref queued, 0);
                if (disposed) return;
                debounce?.Dispose();
                debounce = UiScheduler.Current.At(ui, DateTimeOffset.UtcNow.AddMilliseconds(200), () =>
                {
                    debounce = null;
                    changed();
                });
            });
        }
        public void Dispose()
        {
            disposed = true;
            watcher.Dispose();
            debounce?.Dispose();
        }
    }
}
