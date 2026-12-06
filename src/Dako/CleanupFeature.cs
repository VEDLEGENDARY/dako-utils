using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Icons;
using Dako.Motion;
using Microsoft.VisualBasic.FileIO;

namespace Dako;

internal sealed record CleanupFile(string Path, long Bytes, DateTime Modified)
{
    public string Label => $"{System.IO.Path.GetFileName(Path)}   ·   {Bytes / 1024d:N0} KB   ·   {Modified.ToLocalTime():d}";
}

internal sealed record CleanupLocation(string Name, string Path, int Days)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 60 && !Name.Any(char.IsControl)
        && Path is not null && System.IO.Path.IsPathFullyQualified(Path) && Days is 1 or 7 or 30 or 90;
    public string Label => $"{Name} · {Days} days";
}

internal sealed class CleanupFeature(Func<AppSettings>? read = null, Action<AppSettings>? save = null) : IOpenableFeature
{
    internal const string Id = "cleanup";
    private sealed record CleanerRow(CleanupFile File, double Fraction);
    private static readonly (string Folder, string Process, string Name)[] Browsers =
    [
        (@"Google\Chrome\User Data", "chrome", "Chrome"),
        (@"Microsoft\Edge\User Data", "msedge", "Edge")
    ];
    private Window? overlay;

    private static Icon FileIcon(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".heic" => Icon.Capture,
        ".mp4" or ".mkv" or ".mov" or ".webm" or ".avi" => Icon.Video,
        ".mp3" or ".m4a" or ".flac" or ".wav" or ".ogg" => Icon.Music,
        ".iso" or ".vhd" or ".vhdx" => Icon.Drive,
        ".txt" or ".md" or ".rtf" => Icon.Note,
        _ => Icon.File
    };

    public void Dispose() => overlay?.Close();

    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityCleanupOpenCleanerAndUninstaller"), Open);

    public void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeatureCleaner"), 720, 470, Build, value => overlay = value);

    private FrameworkElement Build(Window window)
    {
        var tabs = new TabControl { Margin = new Thickness(10) };
        tabs.Items.Add(new TabItem { Header = "Cleaner", Content = Cleaner(window) });
        tabs.Items.Add(new TabItem { Header = "Uninstaller", Content = Uninstaller(window) });
        return tabs;
    }

    private FrameworkElement Cleaner(Window owner)
    {
        var root = new DockPanel { Margin = new Thickness(10) };
        var header = new StackPanel();
        var status = new TextBlock { Text = "Choose an age and scan a folder. Selected files go to the Recycle Bin.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        header.Children.Add(status);
        var buttons = new WrapPanel();
        header.Children.Add(buttons);
        var savedPanel = new StackPanel();
        header.Children.Add(savedPanel);
        var age = new ComboBox { ItemsSource = new[] { "Older than 1 day", "Older than 7 days", "Older than 30 days", "Older than 90 days" },
            SelectedIndex = 1 };
        System.Windows.Automation.AutomationProperties.SetName(age, "Minimum file age");
        buttons.Children.Add(age);
        var subfolders = new CheckBox { Content = "Include subfolders", Margin = new Thickness(8, 3, 0, 0) };
        buttons.Children.Add(subfolders);
        var filter = new TextBox { ToolTip = "Filter by filename", Margin = new Thickness(0, 5, 0, 5) };
        System.Windows.Automation.AutomationProperties.SetName(filter, "Filter candidate files");
        header.Children.Add(filter);
        var sort = new ComboBox { ItemsSource = new[] { "Largest first", "Oldest first", "Filename" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(sort, "Sort cleanup candidates");
        buttons.Children.Add(sort);
        var progress = new TaskProgress(cancelKey: "UtilityCleanupCancelScan");
        header.Children.Add(progress);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var list = new RichList<CleanerRow, string>(row => row.File.Path, row => new RichRow(row.File.Label, FileIcon(row.File.Path),
            Detail: string.Join(" › ", (Path.GetDirectoryName(row.File.Path) ?? string.Empty)
                .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)), Fraction: row.Fraction), StringComparer.OrdinalIgnoreCase)
            { SelectionMode = SelectionMode.Extended };
        list.ItemContainerStyle = new Style(typeof(ListBoxItem));
        list.ItemContainerStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
            new System.Windows.Data.Binding("File.Path")));
        list.ItemContainerStyle.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty,
            new System.Windows.Data.Binding("File.Label")));
        var selection = new RollingText(lineHeight: 18);
        selection.Update(ShellStrings.Text("UtilityCleanupNoFilesSelected"), countsDown: false);
        DockPanel.SetDock(selection, Dock.Bottom);
        root.Children.Add(selection);
        list.SelectionChanged += (_, _) => selection.Update(SelectionSummary(SelectedFiles()), countsDown: true);
        var rowExits = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        var filePanel = new Grid { Children = { list, rowExits } };
        list.Unloaded += (_, _) => rowExits.Children.Clear();
        root.Children.Add(filePanel);

        IEnumerable<CleanupFile> SelectedFiles() => list.SelectedItems.Cast<CleanerRow>().Select(row => row.File);
        bool scanning = false;
        CancellationTokenSource? scanCancellation = null;
        owner.Closed += (_, _) => scanCancellation?.Cancel();
        string? lastFolder = null;
        bool browserCacheScan = false;
        IReadOnlyList<CleanupFile> candidates = [];
        var savedList = new ComboBox { DisplayMemberPath = nameof(CleanupLocation.Label) };
        System.Windows.Automation.AutomationProperties.SetName(savedList, "Saved Cleaner locations");
        if (read is not null && save is not null)
        {
            savedPanel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCleanupSavedDownloadFolders")));
            savedPanel.Children.Add(savedList);
            var name = new TextBox { MaxLength = 60 };
            System.Windows.Automation.AutomationProperties.SetName(name, "Saved folder name");
            name.ToolTip = "Optional name, such as Telegram or Discord";
            savedPanel.Children.Add(name);
            var locationActions = new WrapPanel();
            savedPanel.Children.Add(locationActions);
            void RefreshLocations(string? select = null)
            {
                var locations = read().CleanupLocations.ToArray();
                savedList.ItemsSource = locations;
                savedList.SelectedItem = locations.FirstOrDefault(location => string.Equals(location.Path, select, StringComparison.OrdinalIgnoreCase))
                    ?? locations.FirstOrDefault();
            }
            RefreshLocations();
            locationActions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupSaveLastFolderAndAge"), () =>
            {
                if (lastFolder is null || scanning)
                    return;
                var label = string.IsNullOrWhiteSpace(name.Text) ? new DirectoryInfo(lastFolder).Name : name.Text.Trim();
                var next = new CleanupLocation(label, lastFolder, DaysForIndex(age.SelectedIndex));
                if (!next.Valid)
                    throw new InvalidOperationException("Enter a folder name with up to 60 characters.");
                var current = read();
                var other = current.CleanupLocations.Where(item => !string.Equals(item.Path, next.Path, StringComparison.OrdinalIgnoreCase)).ToList();
                if (other.Count >= 20)
                    throw new InvalidOperationException("Remove a saved folder before adding another.");
                save(current with { CleanupLocations = [.. other, next] });
                RefreshLocations(next.Path);
            }));
            locationActions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupScanSavedFolder"), () =>
            {
                if (scanning || savedList.SelectedItem is not CleanupLocation location)
                    return;
                lastFolder = null;
                age.SelectedIndex = IndexForDays(location.Days);
                _ = Scan(location.Path);
            }));
            locationActions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupForgetSavedFolder"), () =>
            {
                if (savedList.SelectedItem is not CleanupLocation location)
                    return;
                var current = read();
                save(current with { CleanupLocations = current.CleanupLocations.Where(item => item != location).ToList() });
                RefreshLocations();
            }));
            savedList.SelectionChanged += (_, _) => savedList.ToolTip = (savedList.SelectedItem as CleanupLocation)?.Path;
            savedList.ToolTip = (savedList.SelectedItem as CleanupLocation)?.Path;
        }
        void DisplayCandidates()
        {
            var visible = FilterCandidates(candidates, filter.Text.Trim(), sort.SelectedIndex);
            long largest = Math.Max(1, candidates.Count == 0 ? 0 : candidates.Max(file => file.Bytes));
            list.Reconcile(visible.Select(file => new CleanerRow(file, file.Bytes / (double)largest)).ToArray());
            if (lastFolder is not null)
                status.Text = $"Showing {visible.Count} of {candidates.Count} candidates in {lastFolder}.";
            else if (browserCacheScan)
                status.Text = $"Showing {visible.Count} of {candidates.Count} Chrome and Edge cache candidates.";
        }
        filter.TextChanged += (_, _) => { if (!scanning) DisplayCandidates(); };
        sort.SelectionChanged += (_, _) => { if (!scanning) DisplayCandidates(); };
        async Task Scan(string? folder)
        {
            if (scanning)
                return;
            scanning = true;
            using var cancellation = new CancellationTokenSource();
            scanCancellation = cancellation;
            progress.Begin(ShellStrings.Text("TaskProgressScan"), cancellation.Cancel);
            age.IsEnabled = subfolders.IsEnabled = false;
            lastFolder = folder;
            browserCacheScan = folder is null;
            int days = DaysForIndex(age.SelectedIndex);
            bool recursive = subfolders.IsChecked == true;
            status.Text = folder is null ? "Scanning Chrome and Edge caches…" : "Scanning " + folder;
            candidates = [];
            list.Reconcile([]);
            try
            {
                candidates = await Task.Run(() => folder is null
                    ? BrowserCacheCandidates(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), days, cancellation.Token)
                    : Candidates(folder, days, recursive, cancellation.Token), cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                DisplayCandidates();
                progress.Complete(ShellStrings.Text("TaskProgressComplete"));
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                progress.Reset();
                candidates = [];
                status.Text = "Scan canceled.";
            }
            catch (Exception error) { progress.Reset(); status.Text = error.Message; }
            finally
            {
                scanCancellation = null;
                scanning = false;
                age.IsEnabled = subfolders.IsEnabled = true;
            }
        }

        age.SelectionChanged += (_, _) =>
        {
            if (lastFolder is not null || browserCacheScan)
                _ = Scan(lastFolder);
        };
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupScanUserTemp"), () => _ = Scan(Path.GetTempPath())));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupScanWindowsTemp"), () =>
            _ = Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"))));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupScanDownloads"), () => _ = Scan(IslandDownloads.Folder())));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupScanBrowserCaches"), () => _ = Scan(null)));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupChooseDownloadsFolder"), () =>
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a download folder" };
            if (picker.ShowDialog(owner) == true)
                _ = Scan(picker.FolderName);
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupSelectVisibleFiles"), list.SelectAll));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupCopySelectedPaths"), () =>
        {
            if (list.SelectedItems.Count > 0)
                Clipboard.SetText(string.Join(Environment.NewLine, SelectedFiles().Select(item => item.Path)));
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupRecycleSelected"), async () =>
        {
            var selected = SelectedFiles().ToArray();
            if (selected.Length == 0)
                return;
            if (browserCacheScan)
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (var browser in Browsers)
                {
                    var prefix = Path.Combine(local, browser.Folder) + Path.DirectorySeparatorChar;
                    if (!selected.Any(file => file.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ||
                        !IsRunning(browser.Process))
                        continue;
                    status.Text = $"Close {browser.Name} before recycling its cache files.";
                    return;
                }
            }
            if (!await DakoDialogs.Confirm(owner, string.Format(ShellStrings.Text("DialogRecycleFiles"), selected.Length), Program.AppName))
                return;
            var recycled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in selected)
            {
                try
                {
                    var file = new FileInfo(item.Path);
                    if (file.Exists && file.LastWriteTimeUtc == item.Modified && file.Length == item.Bytes && !HasLinkedAncestor(file))
                    {
                        FileSystem.DeleteFile(file.FullName, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        recycled.Add(item.Path);
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    SettingsStore.Log(error);
                }
            }
            foreach (var row in list.Items.Cast<CleanerRow>().Where(row => recycled.Contains(row.File.Path)))
                if (list.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement visual)
                    MotionEffects.FadeRowExit(filePanel, rowExits, visual, row.File.Label);
            candidates = candidates.Where(item => !recycled.Contains(item.Path)).ToArray();
            DisplayCandidates();
            status.Text = $"Moved {recycled.Count} of {selected.Length} files to the Recycle Bin.";
        }));
        return root;
    }

    private static bool IsRunning(string executable)
    {
        var processes = System.Diagnostics.Process.GetProcessesByName(executable);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    }

    internal static IReadOnlyList<CleanupFile> BrowserCacheCandidates(string localData, int days, CancellationToken cancellation)
    {
        var files = new List<CleanupFile>();
        var cutoff = DateTime.UtcNow.AddDays(-days);
        foreach (var browser in Browsers)
        {
            cancellation.ThrowIfCancellationRequested();
            var root = new DirectoryInfo(Path.Combine(localData, browser.Folder));
            if (!root.Exists)
                continue;
            foreach (var profile in root.EnumerateDirectories("*", new EnumerationOptions
                { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                cancellation.ThrowIfCancellationRequested();
                if (profile.Name != "Default" && (!profile.Name.StartsWith("Profile ", StringComparison.Ordinal) ||
                    !int.TryParse(profile.Name.AsSpan(8), out _)))
                    continue;
                var folder = Path.Combine(profile.FullName, "Cache", "Cache_Data");
                if (!Directory.Exists(folder))
                    continue;
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions
                    { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    cancellation.ThrowIfCancellationRequested();
                    // Chromium simple-cache entries use a 16-digit hex key and a stream suffix.
                    if (file.Name.Length != 18 || file.Name[16] != '_' || file.Name[17] is not ('0' or '1') ||
                        !file.Name[..16].All(Uri.IsHexDigit) || file.LastWriteTimeUtc >= cutoff || HasLinkedAncestor(file))
                        continue;
                    files.Add(new(file.FullName, file.Length, file.LastWriteTimeUtc));
                }
            }
        }
        return files.OrderByDescending(file => file.Bytes).Take(500).ToArray();
    }

    internal static int DaysForIndex(int index) => index switch { 0 => 1, 2 => 30, 3 => 90, _ => 7 };
    internal static int IndexForDays(int days) => days switch { 1 => 0, 30 => 2, 90 => 3, _ => 1 };

    internal static IReadOnlyList<CleanupFile> FilterCandidates(IEnumerable<CleanupFile> files, string query, int sort)
    {
        var visible = files.Where(file => Path.GetFileName(file.Path).Contains(query, StringComparison.CurrentCultureIgnoreCase));
        return (sort switch
        {
            1 => visible.OrderBy(file => file.Modified),
            2 => visible.OrderBy(file => Path.GetFileName(file.Path), StringComparer.CurrentCultureIgnoreCase),
            _ => visible.OrderByDescending(file => file.Bytes)
        }).ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string SelectionSummary(IEnumerable<CleanupFile> selected)
    {
        var files = selected.ToArray();
        return files.Length == 0 ? "No files selected" : $"{files.Length} selected · {files.Sum(file => (double)file.Bytes) / 1024:N0} KB";
    }

    internal static IReadOnlyList<CleanupFile> Candidates(string folder, int days = 7, bool recursive = false,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var cutoff = DateTime.UtcNow.AddDays(-days);
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            RecurseSubdirectories = recursive,
            MaxRecursionDepth = 8
        };
        return new DirectoryInfo(folder).EnumerateFiles("*", options)
            .Where(file =>
            {
                cancellation.ThrowIfCancellationRequested();
                return file.LastWriteTimeUtc < cutoff;
            })
            .Select(file => new CleanupFile(file.FullName, file.Length, file.LastWriteTimeUtc))
            .OrderByDescending(file => file.Bytes).Take(500).ToArray();
    }

    internal static bool HasLinkedAncestor(FileInfo file)
    {
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            return true;
        for (var folder = file.Directory; folder is not null; folder = folder.Parent)
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0)
                return true;
        return false;
    }

    private static FrameworkElement Uninstaller(Window owner)
    {
        var root = new DockPanel { Margin = new Thickness(10) };
        var bar = new StackPanel();
        const string searchLabel = "Search installed desktop apps";
        bar.Children.Add(UtilityUi.Text(searchLabel));
        var text = new TextBox { Margin = new Thickness(2, 0, 2, 4) };
        System.Windows.Automation.AutomationProperties.SetName(text, searchLabel);
        bar.Children.Add(text);
        var buttons = new WrapPanel();
        bar.Children.Add(buttons);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        var list = new ListBox { DisplayMemberPath = nameof(InstalledApplication.Label) };
        var status = UtilityUi.Text(string.Empty);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        root.Children.Add(list);
        IReadOnlyList<InstalledApplication> installed = [];
        bool refreshing = false;
        var sort = new ComboBox { ItemsSource = new[] { "Name", "Publisher" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(sort, "Sort installed apps");
        buttons.Children.Add(sort);
        void Search()
        {
            var selected = list.SelectedItem;
            var matches = installed.Where(item => item.Label.Contains(text.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
            var results = (sort.SelectedIndex == 1 ? matches.OrderBy(item => item.Publisher, StringComparer.CurrentCultureIgnoreCase)
                : matches.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
            list.ItemsSource = results;
            list.SelectedItem = selected;
            status.Text = $"Showing {results.Length} of {installed.Count} desktop apps.";
        }
        async Task Refresh()
        {
            if (refreshing)
                return;
            refreshing = true;
            try { installed = await Task.Run(AppUninstaller.Read); }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = "Windows could not enumerate installed desktop apps.";
                return;
            }
            finally { refreshing = false; }
            Search();
        }

        text.TextChanged += (_, _) => Search();
        sort.SelectionChanged += (_, _) => Search();
        owner.Loaded += (_, _) => _ = Refresh();
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("IslandCalendarRefresh"), () => _ = Refresh()));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupCopyAppDetails"), () =>
        {
            if (list.SelectedItem is InstalledApplication item)
                Clipboard.SetText(item.Label);
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupRunUninstaller"), async () =>
        {
            if (list.SelectedItem is InstalledApplication item && await DakoDialogs.Confirm(owner, string.Format(ShellStrings.Text("DialogAppUninstall"), item.Name), Program.AppName))
            {
                try
                {
                    AppUninstaller.Run(item);
                    status.Text = $"Opened the uninstaller for {item.Name}.";
                }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    status.Text = error.Message;
                }
            }
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCleanupOpenInstalledApps"), () => UtilityUi.ShellOpen("ms-settings:appsfeatures")));
        return root;
    }
}
