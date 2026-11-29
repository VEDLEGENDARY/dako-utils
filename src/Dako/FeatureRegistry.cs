using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Dako;

internal enum Capability { Microphone, Camera, ScreenCapture, Notifications, Startup, Elevation }

internal interface IFeature : IDisposable
{
    void Start() { }
    void SettingsChanged() { }
    FrameworkElement? SettingsView { get; }
}

internal sealed record FeatureRegistration(
    string Id, string Name, string Tab, Func<IFeature> Create, params Capability[] RequiredCapabilities);

internal sealed class FeatureRegistry(params FeatureRegistration[] catalog) : IDisposable
{
    private readonly Dictionary<string, IFeature> active = new();
    private readonly HashSet<string> failed = new(StringComparer.Ordinal);
    internal IReadOnlyList<FeatureRegistration> Catalog { get; } = catalog;

    internal IFeature? Active(string id) => active.GetValueOrDefault(id);
    internal bool Failed(string id) => failed.Contains(id);

    internal void Apply(IReadOnlySet<string> installed, bool recoverFailures = false)
    {
        foreach (var entry in Catalog)
        {
            if (installed.Contains(entry.Id))
            {
                if (failed.Contains(entry.Id))
                    continue;
                try
                {
                    if (active.TryGetValue(entry.Id, out var running))
                        running.SettingsChanged();
                    else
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
                if (active.Remove(entry.Id, out var feature))
                    feature.Dispose();
            }
        }
    }

    internal void Retry(string id)
    {
        if (!failed.Contains(id))
            return;
        Start(Catalog.First(entry => entry.Id == id));
        failed.Remove(id);
    }

    private void Start(FeatureRegistration entry)
    {
        var feature = entry.Create();
        try
        {
            feature.Start();
            active.Add(entry.Id, feature);
        }
        catch
        {
            DisposeFeature(feature);
            throw;
        }
    }

    private static void DisposeFeature(IFeature feature)
    {
        try { feature.Dispose(); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    public void Dispose()
    {
        foreach (var feature in active.Values)
            DisposeFeature(feature);
        active.Clear();
        failed.Clear();
    }
}
