using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Dako;

internal sealed class CommandIndex : IDisposable
{
    private readonly List<Root> roots = [];
    private readonly PackagedCommandIndex packaged = new();

    internal event Action? PackageCatalogChanged
    {
        add => packaged.Changed += value;
        remove => packaged.Changed -= value;
    }

    internal CommandIndex()
    {
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.Programs), apps: true);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), apps: true);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), apps: false);
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), apps: false);
        AddRoot(IslandDownloads.Folder(), apps: false);
    }

    private void AddRoot(string path, bool apps)
    {
        if (string.IsNullOrWhiteSpace(path) || roots.Any(root => root.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            return;
        roots.Add(new Root(path, apps));
    }

    internal async Task<QuickAction[]> ReadAsync()
    {
        var applications = packaged.ReadAsync();
        var local = await Task.Run(() => roots.SelectMany(root => root.Read()).ToArray()).ConfigureAwait(false);
        return local.Concat(await applications.ConfigureAwait(false)).ToArray();
    }

    public void Dispose()
    {
        packaged.Dispose();
        foreach (var root in roots)
            root.Dispose();
    }

    private sealed class Root : IDisposable
    {
        private readonly bool apps;
        private readonly FileSystemWatcher? watcher;
        private readonly object gate = new();
        private readonly Dictionary<string, QuickAction> entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase);
        private bool rebuild = true;
        internal string Path { get; }

        internal Root(string path, bool apps)
        {
            Path = path;
            this.apps = apps;
            try
            {
                if (!Directory.Exists(path)) return;
                watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = apps,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                };
                watcher.Created += (_, e) => Change(e.FullPath);
                watcher.Deleted += (_, e) => Change(e.FullPath);
                watcher.Renamed += (_, e) => { Change(e.OldFullPath); Change(e.FullPath); };
                watcher.Error += (_, _) => { lock (gate) rebuild = true; };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                watcher?.Dispose();
                watcher = null;
                SettingsStore.Log(error);
            }
        }

        private void Change(string path)
        {
            lock (gate)
            {
                if (apps && !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || pending.Count >= 1024)
                    rebuild = true;
                else
                    pending.Add(path);
            }
        }

        internal QuickAction[] Read()
        {
            lock (gate)
            {
                try
                {
                    if (rebuild)
                    {
                        entries.Clear();
                        var options = new EnumerationOptions { RecurseSubdirectories = apps, MaxRecursionDepth = 6,
                            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                        var matches = Directory.EnumerateFileSystemEntries(Path, apps ? "*.lnk" : "*", options);
                        foreach (var path in matches.Take(apps ? 500 : 250))
                            Upsert(path);
                        rebuild = false;
                        pending.Clear();
                    }
                    else
                    {
                        foreach (var path in pending)
                            Upsert(path);
                        pending.Clear();
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    rebuild = true;
                }
                return entries.Values.Take(apps ? 500 : 250).ToArray();
            }
        }

        private void Upsert(string path)
        {
            bool directory = !apps && Directory.Exists(path);
            if (!directory && !File.Exists(path))
            {
                entries.Remove(path);
                return;
            }
            var name = apps ? System.IO.Path.GetFileNameWithoutExtension(path) : System.IO.Path.GetFileName(path);
            string kind = apps ? "App" : directory ? "Folder" : "File";
            entries[path] = new($"{kind} · {name}", () => UtilityUi.ShellOpen(path), path, apps ? QuickCategory.Apps : QuickCategory.Files);
        }

        public void Dispose() => watcher?.Dispose();
    }
}
