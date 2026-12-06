using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;

namespace Dako;

internal sealed class DebouncedFileWatch(Dispatcher dispatcher, TimeSpan delay, Action changed,
    bool restartDelay = false, DispatcherPriority priority = DispatcherPriority.Background, Action? invalidate = null) : IDisposable
{
    private readonly List<FileSystemWatcher> watchers = [];
    private IDisposable? pending;
    private int posted;
    private bool disposed;

    internal bool Watch(string directory, Func<FileSystemEventArgs, bool> relevant, bool recursive = false)
    {
        if (!Directory.Exists(directory)) return false;
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = recursive,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += OnChange;
            watcher.Changed += OnChange;
            watcher.Deleted += OnChange;
            watcher.Renamed += OnChange;
            watcher.Error += (_, _) => Queue();
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose();
            SettingsStore.Log(error);
            return false;
        }

        void OnChange(object sender, FileSystemEventArgs args)
        {
            if (relevant(args)) Queue();
        }
    }

    private void Queue()
    {
        invalidate?.Invoke();
        if (Interlocked.Exchange(ref posted, 1) != 0) return;
        dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref posted, 0);
            if (disposed) return;
            if (restartDelay) Disposal.Clear(ref pending);
            pending ??= UiScheduler.Current.After(dispatcher, delay, () =>
            {
                pending = null;
                changed();
            });
        }, priority);
    }

    public void Dispose()
    {
        disposed = true;
        Disposal.Clear(ref pending);
        foreach (var watcher in watchers) watcher.Dispose();
        watchers.Clear();
    }
}
