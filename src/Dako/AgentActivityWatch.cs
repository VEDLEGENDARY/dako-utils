using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;

namespace Dako;

internal sealed class AgentActivityWatch : IDisposable
{
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly Dispatcher ui;
    private readonly Action changed;
    private int queued;
    private bool disposed;
    private IDisposable? debounce;

    internal AgentActivityWatch(IEnumerable<string> paths, Dispatcher ui, Action changed)
    {
        this.ui = ui;
        this.changed = changed;
        foreach (var path in paths)
        {
            if (!Directory.Exists(path))
                continue;
            try
            {
                var watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watchers.Add(watcher);
                watcher.Changed += FileChanged;
                watcher.Created += FileChanged;
                watcher.Deleted += FileChanged;
                watcher.Renamed += FileChanged;
                watcher.Error += (_, _) => Queue();
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                SettingsStore.Log(error);
            }
        }
    }

    private void FileChanged(object sender, FileSystemEventArgs args)
    {
        var name = args.Name;
        if (name?.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) == true ||
            name?.Contains(".db", StringComparison.OrdinalIgnoreCase) == true)
            Queue();
    }

    private void Queue()
    {
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        ui.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref queued, 0);
            if (disposed) return;
            debounce ??= UiScheduler.Current.At(ui, DateTimeOffset.UtcNow.AddMilliseconds(300), () =>
            {
                debounce = null;
                changed();
            });
        }, DispatcherPriority.Background);
    }

    public void Dispose()
    {
        disposed = true;
        debounce?.Dispose();
        foreach (var watcher in watchers) watcher.Dispose();
        watchers.Clear();
    }
}
