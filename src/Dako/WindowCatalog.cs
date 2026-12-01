using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace Dako;

internal static class WindowCatalog
{
    private static readonly StateSource<IntPtr> Foreground = new(IntPtr.Zero,
        publish => new WindowEvents(3, 3, (_, window) => publish(window), windowObjectsOnly: false,
            reportError: SettingsStore.Log, skipOwnProcess: false));
    private static readonly StateSource<long> Changes = new(0, TrackWindows, SettingsStore.Log);
    private static CatalogLifetime? active;
    private static long generation;
    private static event Action<DesktopWindow>? Destroyed;

    internal static IDisposable WatchForeground(Action<IntPtr> changed, bool includeOwnProcess = false) =>
        Foreground.Watch(window =>
        {
            if (includeOwnProcess || WindowService.ProcessId(window) != (uint)Environment.ProcessId)
                changed(window);
        });
    internal static IDisposable Watch(Action changed) => Changes.Watch(_ => changed());
    internal static IReadOnlyList<DesktopWindow> Snapshot() => active?.State.Snapshot() ?? [];

    internal static IDisposable WatchDestroyed(Action<DesktopWindow> handler)
    {
        var catalog = Watch(() => { });
        Destroyed += handler;
        return new DestroySubscription(catalog, handler);
    }

    private static IDisposable TrackWindows(Action<long> publish)
    {
        var catalog = new CatalogLifetime(publish);
        try
        {
            active = catalog;
            catalog.Start();
            return catalog;
        }
        catch
        {
            catalog.Dispose();
            throw;
        }
    }

    internal static WindowChange? ObjectChange(uint eventId) => eventId switch
    {
        0x8001 => WindowChange.Destroy,
        0x8002 => WindowChange.Show,
        0x8003 => WindowChange.Hide,
        0x800C => WindowChange.Title,
        0x8017 => WindowChange.Cloak,
        0x8018 => WindowChange.Uncloak,
        _ => null
    };

    private sealed class CatalogLifetime(Action<long> publish) : IDisposable
    {
        private readonly FeatureContext context = new();
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private IDisposable? reconcile;
        private bool disposed;
        internal WindowCatalogState State { get; } = new();

        internal void Start()
        {
            context.Own(WatchForeground(handle => Apply(WindowChange.Foreground, handle)));
            void OnObjectEvent(uint type, IntPtr handle)
            {
                if (ObjectChange(type) is { } change)
                    Apply(change, handle);
            }
            context.Own(new WindowEvents(0x8001, 0x8003, OnObjectEvent, reportError: SettingsStore.Log));
            context.Own(new WindowEvents(0x800C, 0x800C, OnObjectEvent, reportError: SettingsStore.Log));
            context.Own(new WindowEvents(0x8017, 0x8018, OnObjectEvent, reportError: SettingsStore.Log));
            context.Own(new WindowEvents(0x0020, 0x0020, (_, _) => QueueReconcile(),
                windowObjectsOnly: false, reportError: SettingsStore.Log));
            State.Reconcile(WindowService.Enumerate());
        }

        private void Apply(WindowChange change, IntPtr handle)
        {
            var window = change is WindowChange.Destroy or WindowChange.Hide or WindowChange.Cloak
                ? null : WindowService.Describe(handle);
            var (changed, destroyed) = State.Apply(change, handle, window);
            if (change == WindowChange.Uncloak && window is null)
                QueueReconcile();
            if (changed) publish(++generation);
            if (destroyed is not null) Destroyed?.Invoke(destroyed);
        }

        private void QueueReconcile()
        {
            if (disposed || reconcile is not null)
                return;
            reconcile = UiScheduler.Current.At(dispatcher, DateTimeOffset.UtcNow.AddMilliseconds(75), () =>
            {
                reconcile = null;
                try
                {
                    if (!disposed && State.Reconcile(WindowService.Enumerate()))
                        publish(++generation);
                }
                catch (Exception error) { SettingsStore.Log(error); }
            });
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            reconcile?.Dispose();
            if (active == this) active = null;
            context.Dispose();
        }
    }

    private sealed class DestroySubscription(IDisposable catalog, Action<DesktopWindow> handler) : IDisposable
    {
        public void Dispose()
        {
            Destroyed -= handler;
            catalog.Dispose();
        }
    }
}
