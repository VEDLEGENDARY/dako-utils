using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed class DiskImageFeature : IFeature
{
    internal const string Id = "disk-images";
    private Window? overlay;
    private string? image;
    private bool running;

    public void Dispose() => overlay?.Close();

    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityDiskImageOpenDiskImages"), Open);
    internal void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeatureDiskImages"), 555, 390, Build, value => overlay = value);

    private FrameworkElement Build(Window owner)
    {
        var panel = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        var path = UtilityUi.Text(image ?? Dako.ShellStrings.Text("UtilityDiskImageChooseAnISOVHDOr"));
        var status = UtilityUi.Text(string.Empty);
        header.Children.Add(path);
        var buttons = new WrapPanel();
        header.Children.Add(buttons);
        header.Children.Add(status);
        var progress = new Controls.TaskProgress();
        header.Children.Add(progress);
        CancellationTokenSource? inspection = null;
        owner.Closed += (_, _) => inspection?.Cancel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        var drives = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = drives });

        async Task Refresh(DiskImageAction action)
        {
            if (image is not { } file)
                return;
            if (running)
            {
                status.Text = "Windows Storage is still busy. Refresh in a moment.";
                return;
            }
            running = true;
            status.Text = string.Empty;
            buttons.IsEnabled = drives.IsEnabled = false;
            using var cancel = action == DiskImageAction.Inspect ? new CancellationTokenSource() : null;
            inspection = cancel;
            progress.Begin(ShellStrings.Text("TaskProgressStorage"), cancel is null ? null : cancel.Cancel);
            try
            {
                var result = await DiskImages.RunAsync(file, action, cancel?.Token ?? default);
                if (overlay != owner)
                    return;
                drives.Children.Clear();
                status.Text = !result.Attached ? "Image is not mounted." : result.Drives.Length == 0
                    ? "Mounted. Windows assigned no drive letters." : $"{result.Drives.Length} mounted { (result.Drives.Length == 1 ? "volume" : "volumes")}";
                foreach (var drive in result.Drives)
                {
                    var row = new WrapPanel();
                    row.Children.Add(UtilityUi.Button(string.Format(Dako.ShellStrings.Text("CommandOpenSurface"), drive), () => _ = OpenVolume(file, drive, null)));
                    row.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDiskImageCopyVolumePath"), () => Clipboard.SetText(drive)));
                    foreach (var name in new[] { "setup.exe", "install.exe" })
                    {
                        var installer = Path.Combine(drive, name);
                        if (File.Exists(installer))
                            row.Children.Add(UtilityUi.Button(string.Format(Dako.ShellStrings.Text("UtilityDiskImageRun"), name), () => _ = OpenVolume(file, drive, name)));
                    }
                    drives.Children.Add(row);
                }
                progress.Complete(ShellStrings.Text("TaskProgressComplete"));
            }
            catch (OperationCanceledException) when (cancel?.IsCancellationRequested == true)
            {
                progress.Reset();
                status.Text = ShellStrings.Text("TaskProgressCanceled");
            }
            catch (Exception error)
            {
                progress.Reset();
                drives.Children.Clear();
                status.Text = error.Message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
                    ?? "Windows Storage could not access this image.";
            }
            finally
            {
                inspection = null;
                running = false;
                buttons.IsEnabled = drives.IsEnabled = true;
            }
        }

        async Task OpenVolume(string file, string drive, string? installer)
        {
            if (running)
                return;
            if (installer is not null && !await DakoDialogs.Confirm(owner, string.Format(ShellStrings.Text("DialogRunFromDisk"), installer, Path.GetFileName(file)), Program.AppName))
                return;
            if (running || overlay != owner) return;
            running = true;
            status.Text = string.Empty;
            buttons.IsEnabled = drives.IsEnabled = false;
            using var cancel = new CancellationTokenSource();
            inspection = cancel;
            progress.Begin(ShellStrings.Text("TaskProgressStorage"), cancel.Cancel);
            try
            {
                var result = await DiskImages.RunAsync(file, DiskImageAction.Inspect, cancel.Token);
                if (overlay != owner)
                    return;
                if (!result.Attached || !result.Drives.Contains(drive, StringComparer.OrdinalIgnoreCase))
                {
                    drives.Children.Clear();
                    progress.Reset();
                    status.Text = "This volume changed. Refresh the image.";
                    return;
                }
                UtilityUi.ShellOpen(installer is null ? drive : Path.Combine(drive, installer));
                progress.Complete(ShellStrings.Text("TaskProgressComplete"));
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                progress.Reset();
                status.Text = ShellStrings.Text("TaskProgressCanceled");
            }
            catch (Exception error) { progress.Reset(); status.Text = error.Message; }
            finally
            {
                inspection = null;
                running = false;
                buttons.IsEnabled = drives.IsEnabled = true;
            }
        }

        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDiskImageChooseImage"), () =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Disk images (*.iso;*.vhd;*.vhdx)|*.iso;*.vhd;*.vhdx" };
            if (picker.ShowDialog(owner) == true)
            {
                image = picker.FileName;
                path.Text = image;
                drives.Children.Clear();
                _ = Refresh(DiskImageAction.Inspect);
            }
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDiskImageMountReadOnly"), () => _ = Refresh(DiskImageAction.Mount)));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("IslandCalendarRefresh"), () => _ = Refresh(DiskImageAction.Inspect)));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDiskImageCopyImagePath"), () =>
        {
            if (image is { } file)
                Clipboard.SetText(file);
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDiskImageOpenImageFolder"), () =>
        {
            if (image is { } file && Path.GetDirectoryName(file) is { } directory && Directory.Exists(directory))
                UtilityUi.ShellOpen(directory);
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDiskImageEject"), () => _ = Refresh(DiskImageAction.Eject)));
        owner.Loaded += (_, _) => _ = Refresh(DiskImageAction.Inspect);
        return panel;
    }
}
