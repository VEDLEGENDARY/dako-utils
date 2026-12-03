using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dako;

internal sealed class AutoQuitFeature(Func<AppSettings> read, Action<AppSettings> save) : IFeature
{
    internal const string Id = "auto-quit";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<uint, IDisposable> pending = new();
    private IDisposable? windows;

    public void Start() => SettingsChanged();
    public void SettingsChanged()
    {
        if (read().AutoQuitApps.Count > 0)
            windows ??= WindowCatalog.WatchDestroyed(WindowClosed);
        else
            Dispose();
    }

    private void WindowClosed(DesktopWindow closed)
    {
        var process = closed.ProcessId;
        var path = ProcessCatalog.Executable(process);
        if (path is null || !read().AutoQuitApps.Contains(path, StringComparer.OrdinalIgnoreCase) ||
            WindowCatalog.Snapshot().Any(window => window.ProcessId == process))
            return;
        var started = ProcessStarted(process);
        if (started is null)
            return;
        if (pending.Remove(process, out var prior)) prior.Dispose();
        pending[process] = UiScheduler.Current.After(ui, TimeSpan.FromMilliseconds(450), () =>
        {
            pending.Remove(process);
            if (read().AutoQuitApps.Contains(path, StringComparer.OrdinalIgnoreCase) && ProcessStarted(process) == started)
                WindowService.RequestBackgroundClose(process);
        });
    }

    private static DateTime? ProcessStarted(uint id)
    {
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var applications = new ListBox { DisplayMemberPath = nameof(AppItem.Name) };
            void Update() => applications.ItemsSource = read().AutoQuitApps.Order(StringComparer.OrdinalIgnoreCase)
                .Select(path => new AppItem(Path.GetFileName(path), path)).ToArray();
            var listName = ShellStrings.Text("AutoQuitApps");
            System.Windows.Automation.AutomationProperties.SetName(applications, listName);
            Update();
            return SettingsSchema.Rows(
                SettingsSchema.Info(ShellStrings.Text("AutoQuitDescription")),
                new SettingsSchema.Row(listName, () => applications),
                SettingsSchema.Action(ShellStrings.Text("AutoQuitAddApp"), Add),
                SettingsSchema.Action(ShellStrings.Text("AutoQuitRemoveApp"), Remove));

            void Add()
            {
                var dialog = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", CheckFileExists = true };
                if (dialog.ShowDialog() == true)
                {
                    var next = new HashSet<string>(read().AutoQuitApps, StringComparer.OrdinalIgnoreCase) { dialog.FileName };
                    save(read() with { AutoQuitApps = next });
                    Update();
                }
            }

            void Remove()
            {
                if (applications.SelectedItem is not AppItem selected) return;
                var next = new HashSet<string>(read().AutoQuitApps, StringComparer.OrdinalIgnoreCase);
                next.Remove(selected.Path);
                save(read() with { AutoQuitApps = next });
                Update();
            }
        }
    }

    public void Dispose()
    {
        windows?.Dispose();
        windows = null;
        foreach (var job in pending.Values) job.Dispose();
        pending.Clear();
    }

    private sealed record AppItem(string Name, string Path);
}
