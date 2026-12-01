using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel;

namespace Dako;

internal sealed class PackagedCommandIndex : IDisposable
{
    private readonly object gate = new();
    private readonly Func<QuickAction[]> enumerate;
    private readonly IDisposable? watch;
    private Task<QuickAction[]>? snapshot;
    private long catalogVersion;
    private long snapshotVersion;
    private bool disposed;

    internal PackagedCommandIndex()
        : this(() => PackagedApps.Find().ToArray(), CatalogSubscription.TryStart) { }

    internal PackagedCommandIndex(Func<QuickAction[]> enumerate, Func<Action, IDisposable?> subscribe)
    {
        this.enumerate = enumerate;
        watch = subscribe(Invalidate);
    }

    // Windows can raise catalog notifications on another thread.
    internal event Action? Changed;

    internal async Task<QuickAction[]> ReadAsync()
    {
        while (true)
        {
            Task<QuickAction[]> current;
            lock (gate)
            {
                if (disposed) return [];
                if (snapshot is null || snapshot.IsCompleted && (watch is null || snapshotVersion != catalogVersion))
                {
                    snapshotVersion = catalogVersion;
                    snapshot = Task.Run(enumerate);
                }
                current = snapshot;
            }

            QuickAction[] items;
            try { items = await current.ConfigureAwait(false); }
            catch
            {
                lock (gate)
                {
                    if (disposed) return [];
                    if (snapshot != current || snapshotVersion != catalogVersion) continue;
                    snapshot = null;
                }
                throw;
            }

            lock (gate)
            {
                if (disposed) return [];
                if (watch is null || (snapshot == current && snapshotVersion == catalogVersion)) return items;
            }
        }
    }

    private void Invalidate()
    {
        Action? notify;
        lock (gate)
        {
            if (disposed) return;
            catalogVersion++;
            notify = Changed;
        }
        notify?.Invoke();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            snapshot = null;
            Changed = null;
        }
        watch?.Dispose();
    }

    private sealed class CatalogSubscription(PackageCatalog catalog, Action update) : IDisposable
    {
        internal static CatalogSubscription? TryStart(Action update)
        {
            CatalogSubscription? subscription = null;
            try
            {
                subscription = new CatalogSubscription(PackageCatalog.OpenForCurrentUser(), update);
                subscription.Start();
                return subscription;
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
                subscription?.Dispose();
                SettingsStore.Log(error);
                return null;
            }
        }

        private void Start()
        {
            catalog.PackageInstalling += Installing;
            catalog.PackageUpdating += Updating;
            catalog.PackageUninstalling += Uninstalling;
            catalog.PackageStatusChanged += StatusChanged;
        }

        private void Installing(PackageCatalog sender, PackageInstallingEventArgs args)
        {
            if (args.IsComplete) update();
        }

        private void Updating(PackageCatalog sender, PackageUpdatingEventArgs args)
        {
            if (args.IsComplete) update();
        }

        private void Uninstalling(PackageCatalog sender, PackageUninstallingEventArgs args)
        {
            if (args.IsComplete) update();
        }

        private void StatusChanged(PackageCatalog sender, PackageStatusChangedEventArgs args) => update();

        public void Dispose()
        {
            catalog.PackageInstalling -= Installing;
            catalog.PackageUpdating -= Updating;
            catalog.PackageUninstalling -= Uninstalling;
            catalog.PackageStatusChanged -= StatusChanged;
        }
    }
}
