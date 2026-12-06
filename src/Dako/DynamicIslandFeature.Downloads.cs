using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.NotificationCenter;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed partial class DynamicIslandFeature
{
    private IslandDownloadsPage DownloadsView()
    {
        if (downloadsWatcher is null)
        {
            rebuildDownloads = true;
            MarkDownloadsDirty();
            ScheduleDownloadEventScan();
        }
        return new IslandDownloadsPage(ChooseDownloadsFolder, () => SetDownloadsFolder(string.Empty),
            () => sectionsButton?.Focus(), RunDownloadAction);
    }

    private void RunDownloadAction(DownloadAction action, string name, int generation)
    {
        if (downloadsPage is null || generation != downloadsFolderGeneration)
            return;

        string folder = downloadsFolder;
        string path = Path.Combine(folder, name);
        switch (action)
        {
            case DownloadAction.Open:
                Open(File.Exists(path) ? path : folder);
                break;
            case DownloadAction.Reveal:
                if (!IslandDownloads.TryReveal(path))
                    Open(folder);
                break;
            case DownloadAction.AddToShelf:
                try { shelf?.Invoke()?.AddFiles([path]); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { SettingsStore.Log(error); }
                break;
        }
    }

    private void UpdateDownloadsHeading()
    {
        if (downloadsHeading is null)
            return;
        downloadsHeading.Visibility = !showingSections && activeSection == IslandSection.Downloads && downloadsFolder.Length > 0 && !downloadsFolderUnavailable
            ? Visibility.Visible : Visibility.Collapsed;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(downloadsFolder));
        if (string.IsNullOrEmpty(name))
            name = downloadsFolder;
        var label = new DockPanel();
        var icon = Label("\uE838", 12);
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Island.NeutralMuted");
        icon.Margin = new Thickness(0, 0, 4, 0);
        DockPanel.SetDock(icon, Dock.Left);
        label.Children.Add(icon);
        var chevron = Label("⌄", 9, true);
        chevron.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(chevron, Dock.Right);
        label.Children.Add(chevron);
        label.Children.Add(new MiddleEllipsisText(name) { VerticalAlignment = VerticalAlignment.Center });
        downloadsHeading.Content = label;
        downloadsHeading.ToolTip = downloadsFolder;
        AutomationProperties.SetName(downloadsHeading, Text("IslandDownloads") + ": " + name);
    }

    private void ShowDownloadsFolderMenu()
    {
        if (downloadsHeading is null)
            return;
        var menu = BuildDownloadsFolderMenu();
        downloadsHeading.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private ContextMenu BuildDownloadsFolderMenu()
    {
        var menu = new SurfaceContextMenu { PlacementTarget = downloadsHeading };
        var choose = new MenuItem { Header = Text("IslandDownloadChooseFolder") };
        choose.Click += (_, _) => ChooseDownloadsFolder();
        menu.Items.Add(choose);
        var clear = new MenuItem { Header = Text("IslandDownloadClearFolder") };
        clear.Click += (_, _) => SetDownloadsFolder(string.Empty);
        menu.Items.Add(clear);
        menu.Opened += (_, _) => downloadsMenuOpen = true;
        menu.Closed += (_, _) => { downloadsMenuOpen = false; ScheduleHover(); };
        return menu;
    }

    private void ChooseDownloadsFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Text("IslandDownloadChooseFolder") };
        if (Directory.Exists(downloadsFolder))
            dialog.InitialDirectory = downloadsFolder;
        var keepOpen = pinned;
        pinned = true;
        try
        {
            if (dialog.ShowDialog() == true)
                SetDownloadsFolder(dialog.FolderName);
        }
        finally
        {
            pinned = keepOpen;
            ScheduleHover();
            RenderActivity();
        }
    }

    private void SetDownloadsFolder(string folder)
    {
        save(readSettings() with { IslandDownloadsFolder = folder });
        SyncDownloadsFolder();
    }

    private void SyncDownloadsFolder()
    {
        // Null preserves the Windows Downloads folder for existing preferences;
        // an empty value explicitly forgets the chosen folder.
        var desired = readSettings().IslandDownloadsFolder ?? IslandDownloads.Folder();
        if (string.Equals(desired, downloadsFolder, StringComparison.OrdinalIgnoreCase))
            return;
        downloadsWatcher?.Dispose();
        downloadsWatcher = null;
        downloadEventScan?.Dispose();
        downloadEventScan = null;
        downloadExpiry?.Dispose();
        downloadExpiry = null;
        downloadsFolder = desired;
        rebuildDownloads = true;
        downloadChanges.Clear();
        downloadsFolderGeneration++;
        downloadsFolderUnavailable = false;
        recentDownloads = null;
        Interlocked.Exchange(ref downloadCompleted, 0);
        announcedDownload = 0;
        MarkDownloadsDirty();
        StartDownloadsWatcher();
        ScheduleDownloadEventScan();
        UpdateDownloadsHeading();
        if (!showingSections && activeSection == IslandSection.Downloads)
            RenderDownloads();
    }

    private void StartDownloadsWatcher()
    {
        if (window is not null && !downloadsFolderUnavailable && downloadsWatcher is null && Directory.Exists(downloadsFolder))
        {
            try
            {
                var watcher = new FileSystemWatcher(downloadsFolder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                downloadsWatcher = watcher;
                var dispatcher = window!.Dispatcher;
                int scheduled = 0;
                void Schedule()
                {
                    if (Interlocked.Exchange(ref scheduled, 1) != 0) return;
                    _ = dispatcher.InvokeAsync(() =>
                    {
                        Interlocked.Exchange(ref scheduled, 0);
                        if (downloadsWatcher != watcher) return;
                        MarkDownloadsDirty();
                        ScheduleDownloadEventScan();
                    });
                }
                watcher.Created += (_, args) => { downloadChanges[args.FullPath] = 0; Schedule(); };
                watcher.Deleted += (_, args) => { downloadChanges[args.FullPath] = 0; Schedule(); };
                watcher.Changed += (_, args) => { downloadChanges[args.FullPath] = 0; Schedule(); };
                watcher.Renamed += (_, renamed) =>
                {
                    downloadChanges[renamed.OldFullPath] = 0;
                    downloadChanges[renamed.FullPath] = 0;
                    if (IslandDownloads.IsCompletionRename(renamed.OldFullPath, renamed.FullPath) && File.Exists(renamed.FullPath))
                        _ = dispatcher.InvokeAsync(() =>
                        {
                            if (downloadsWatcher != watcher) return;
                            Interlocked.Exchange(ref downloadCompleted, Environment.TickCount64);
                            mascot?.React(Dako.Core.MascotCue.Celebrate);
                            RenderActivity();
                        });
                    Schedule();
                };
                watcher.Error += (_, _) => _ = dispatcher.InvokeAsync(() =>
                {
                    if (downloadsWatcher != watcher)
                        return;
                    downloadsWatcher = null;
                    watcher.Dispose();
                    rebuildDownloads = true;
                    MarkDownloadsDirty();
                    ScheduleDownloadEventScan();
                });
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                downloadsWatcher?.Dispose();
                downloadsWatcher = null;
            }
        }
    }

    private void MarkDownloadsDirty() => Interlocked.Exchange(ref downloadsDirty, 1);

    private void ScheduleDownloadEventScan(bool retry = false)
    {
        if (window is not { } host || downloadEventScan is not null || downloadsBusy || Volatile.Read(ref downloadsDirty) == 0)
            return;
        downloadEventScan = UiScheduler.Current.After(host.Dispatcher, TimeSpan.FromMilliseconds(retry ? 1000 : 300), () =>
        {
            downloadEventScan = null;
            _ = ScanPendingDownloadsAsync(retry);
        });
    }

    private async Task ScanPendingDownloadsAsync(bool retry)
    {
        if (window is null || downloadsBusy || Interlocked.Exchange(ref downloadsDirty, 0) == 0)
            return;
        try { await RefreshDownloadsAsync(lifecycle); }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (!retry)
                ScheduleDownloadEventScan(retry: true);
            return;
        }
        ScheduleDownloadEventScan();
    }

    private async Task RefreshDownloadsAsync(int revision)
    {
        downloadsBusy = true;
        try
        {
            SyncDownloadsFolder();
            var folder = downloadsFolder;
            var generation = downloadsFolderGeneration;
            var rebuild = rebuildDownloads;
            rebuildDownloads = false;
            var changed = downloadChanges.Keys.Where(path => downloadChanges.TryRemove(path, out _)).ToArray();
            IslandDownloadScan scan;
            try { scan = await Task.Run(() => downloadIndex.Update(folder, rebuild, changed, DateTime.UtcNow)); }
            catch
            {
                if (revision != lifecycle || generation != downloadsFolderGeneration)
                    return;
                foreach (var path in changed)
                    downloadChanges.TryAdd(path, 0);
                rebuildDownloads |= rebuild;
                MarkDownloadsDirty();
                throw;
            }
            if (revision != lifecycle || generation != downloadsFolderGeneration)
                return;
            var previous = recentDownloads;
            bool folderStateChanged = downloadsFolderUnavailable != scan.FolderUnavailable;
            var visibleRowsChanged = folderStateChanged || !IslandDownloads.SameVisibleRows(previous, scan.Items);
            downloadsFolderUnavailable = scan.FolderUnavailable;
            recentDownloads = scan.Items;
            ScheduleDownloadExpiry(scan.Items);
            if (downloadsFolderUnavailable)
            {
                downloadsWatcher?.Dispose();
                downloadsWatcher = null;
            }
            if (visibleRowsChanged)
                UpdateDownloadsHeading();
            if (visibleRowsChanged && !showingSections && activeSection == IslandSection.Downloads)
                RenderDownloads();
            if (downloadsWatcher is null)
                StartDownloadsWatcher();
            RenderActivity();
        }
        finally { downloadsBusy = false; }
    }

    private void ScheduleDownloadExpiry(IReadOnlyList<IslandDownload> downloads)
    {
        downloadExpiry?.Dispose();
        downloadExpiry = null;
        if (window is null)
            return;
        var now = DateTimeOffset.UtcNow;
        var due = downloads.Select(item => new DateTimeOffset(item.Updated, TimeSpan.Zero) +
            (item.Active ? TimeSpan.FromMinutes(2) : item.InProgress ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1)))
            .Where(time => time > now).DefaultIfEmpty().Min();
        if (due != default)
            downloadExpiry = UiScheduler.Current.At(window.Dispatcher, due, () =>
            {
                downloadExpiry = null;
                MarkDownloadsDirty();
                ScheduleDownloadEventScan();
            });
    }

    private void RenderDownloads() =>
        downloadsPage?.Render(downloadsFolder, downloadsFolderGeneration, downloadsFolderUnavailable, recentDownloads,
            shelf?.Invoke() is not null);

    private static Image DownloadStatusIcon(bool active, bool filled = false)
    {
        var color = active ? Dako.ThemeInk.Island : Dako.ThemeInk.Brush("Status.Success");
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(active && !filled ? null : color,
            active && !filled ? new Pen(color, 1.3) : null,
            new EllipseGeometry(new Point(8, 8), 7, 7)));
        var path = active ? Dako.Icons.IconRegistry.DownloadArrowMark : Dako.Icons.IconRegistry.DownloadCompleteMark;
        drawing.Children.Add(new GeometryDrawing(null, new Pen(active && !filled ? color : Dako.ThemeInk.Selected, 1.5)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, path));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 16, Height = 16,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), IsHitTestVisible = false };
    }
}
