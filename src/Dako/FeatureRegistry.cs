using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Dako;

internal enum Capability { Microphone, Camera, ScreenCapture, Notifications, Startup, Elevation }

internal interface IFeature : IDisposable
{
    void Start() { }
    void Start(FeatureContext context) => Start();
    void SettingsChanged() { }
    FrameworkElement? SettingsView { get; }
}

internal interface IOpenableFeature : IFeature
{
    void Open();
}

internal sealed record FeatureRegistration(
    string Id, string Name, string Tab, Func<IFeature> Create, params Capability[] RequiredCapabilities)
{
    internal bool HasBackgroundActivity => Id is DynamicIslandFeature.Id or InputFeature.Id or AppSwitcherFeature.Id
        or ClipboardFeature.Id or QuitProtectionFeature.Id or SoundFeature.Id or SystemMonitorFeature.Id or SnippetsFeature.Id
        or KeepAwakeFeature.Id or BluetoothSleepFeature.Id or WindowLayoutFeature.Id or ShelfFeature.Id
        or ConnectedDevicesFeature.Id or AutoQuitFeature.Id;
}

internal sealed class FeatureRegistry(params FeatureRegistration[] catalog) : IDisposable
{
    private readonly Dictionary<string, FeatureRegistration> registrations = catalog.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
    private readonly Dictionary<string, (IFeature Feature, FeatureContext Context)> active = new(StringComparer.Ordinal);
    private readonly HashSet<string> failed = new(StringComparer.Ordinal);
    internal IReadOnlyList<FeatureRegistration> Catalog { get; } = catalog;

    internal FeatureRegistration? Find(string id) => registrations.GetValueOrDefault(id);
    internal IFeature? Active(string id) => active.TryGetValue(id, out var started) ? started.Feature : null;
    internal bool Failed(string id) => failed.Contains(id);

    internal void Apply(IReadOnlySet<string> installed, bool recoverFailures = false, SettingsChanges? changes = null)
    {
        foreach (var entry in Catalog)
        {
            if (installed.Contains(entry.Id))
            {
                if (failed.Contains(entry.Id))
                    continue;
                try
                {
                    if (!active.ContainsKey(entry.Id))
                        Start(entry);
                }
                catch (Exception error) when (recoverFailures && !active.ContainsKey(entry.Id))
                {
                    failed.Add(entry.Id);
                    SettingsStore.Log(new InvalidOperationException($"Could not start {entry.Name}.", error));
                }
            }
            else
            {
                failed.Remove(entry.Id);
                if (active.Remove(entry.Id, out var started))
                    Stop(started);
            }
        }
        if (changes is not null)
            foreach (var (id, started) in active)
                if (changes.Affects(id))
                    started.Feature.SettingsChanged();
    }

    internal void Retry(string id)
    {
        if (!failed.Contains(id))
            return;
        Start(registrations[id]);
        failed.Remove(id);
    }

    private void Start(FeatureRegistration entry)
    {
        var feature = entry.Create();
        var context = new FeatureContext();
        try
        {
            feature.Start(context);
            active.Add(entry.Id, (feature, context));
        }
        catch
        {
            DisposeFeature(context);
            DisposeFeature(feature);
            throw;
        }
    }

    private static void Stop((IFeature Feature, FeatureContext Context) started)
    {
        DisposeFeature(started.Context);
        DisposeFeature(started.Feature);
    }

    private static void DisposeFeature(IDisposable feature)
    {
        try { feature.Dispose(); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    public void Dispose()
    {
        foreach (var started in active.Values)
            Stop(started);
        active.Clear();
        failed.Clear();
    }
}
