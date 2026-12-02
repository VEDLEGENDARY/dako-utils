using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Dako.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

using static Dako.ShellStrings;

namespace Dako;

internal sealed class ClipboardFeature(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save,
    Func<IntPtr> target, Func<ShelfFeature?>? shelf = null, HistoryStore? historyStore = null) : IFeature
{
    internal const string Id = "clipboard-history";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private IDisposable? clear;
    private IDisposable? capture;
    private IDisposable? retention;
    private DateTimeOffset? retentionDue;
    private bool watchingLock;
    private bool watchingPower;
    private bool watchingClock;
    private List<ClipboardItem> entries = [];
    private HwndSource? source;
    private Window? overlay;
    private Action? refresh;
    private uint observed;
    private long observedAt;
    private int clearAttempts;
    private uint pending;
    private int attempts;
    private ClipboardCaptureWorker? captureWorker;
    private LatestWriter<HistorySnapshot>? writer;
    private readonly HistoryStore history = historyStore ?? new(HistoryStore.DefaultPath, SettingsStore.Log);
    private readonly Dictionary<string, ClipboardItem> byHash = new(StringComparer.Ordinal);
    private bool disposed;
    private bool capturePending;
    private bool historyReady;
    private bool hasUnreadHistory;
    private bool deleteUnreadHistory;
    private bool saveFailed;
    private bool writerReportedFailure;
    internal string? SaveWarning => historyReady && writer is null ? Text("ClipboardHistorySaveWarning") :
        saveFailed ? Text("ClipboardHistoryWriteWarning") : null;

    public void Start(FeatureContext context)
    {
        captureWorker = new ClipboardCaptureWorker();
        _ = LoadHistory();
        source = new HwndSource(new HwndSourceParameters("Dako Clipboard") { ParentWindow = new IntPtr(-3) });
        source.AddHook(ClipboardMessage);
        if (!AddClipboardFormatListener(source.Handle))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        UpdateSystemSubscriptions();
        context.Own(hotkeys.Register("clipboard.open", Text("ClipboardOpen"), 3, 0x48, Open));
        context.Own(hotkeys.Register("clipboard.plain", Text("ClipboardPastePlain"), 3, 0x50,
            () => PastePlain(WindowService.Foreground)));
    }

    private IntPtr ClipboardMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x031D)
            return IntPtr.Zero;
        pending = GetClipboardSequenceNumber();
        attempts = 0;
        ScheduleCapture();
        return IntPtr.Zero;
    }

    internal async Task LoadHistory()
    {
        try
        {
            var loaded = await Task.Run(history.Load);
            if (disposed) return;
            entries = loaded;
            hasUnreadHistory = history.HasUnreadItems;
            writer = new LatestWriter<HistorySnapshot>(TimeSpan.FromMilliseconds(500), PersistHistory, ReportSaveError);
        }
        catch (Exception error) { SettingsStore.Log(error); }
        if (disposed)
            return;
        historyReady = true;
        RebuildHashIndex();
        Prune();
        refresh?.Invoke();
        ScheduleCapture();
    }

    private void PersistHistory(HistorySnapshot snapshot)
    {
        history.Save(snapshot.Items, snapshot.DeleteUnread);
        PublishSaveStatus(false);
        var stored = snapshot.Items.Where(item => item.Image is not null).Select(item => (item.Id, item.Time)).ToHashSet();
        if (stored.Count == 0) return;
        ui.InvokeAsync(() =>
        {
            if (disposed) return;
            for (var index = 0; index < entries.Count; index++)
            {
                var item = entries[index];
                if (item.Image is not null && stored.Contains((item.Id, item.Time)))
                    entries[index] = item with { Image = null };
            }
            RebuildHashIndex();
        }, DispatcherPriority.Background);
    }

    private void ReportSaveError(Exception error)
    {
        SettingsStore.Log(error);
        PublishSaveStatus(true);
    }

    private void PublishSaveStatus(bool failed)
    {
        if (writerReportedFailure == failed) return;
        writerReportedFailure = failed;
        ui.InvokeAsync(() =>
        {
            if (disposed) return;
            saveFailed = failed;
            refresh?.Invoke();
        }, DispatcherPriority.Background);
    }

    internal async Task CopyAsync(ClipboardItem item)
    {
        var source = await ResolveImage(item);
        if (!disposed)
            ClipboardVault.Copy(source);
    }

    private Task<ClipboardItem> ResolveImage(ClipboardItem item)
    {
        item = entries.FirstOrDefault(current => current.Id == item.Id && current.Time == item.Time) ?? item;
        return item.Kind == ClipKind.Image && item.Image is null ? Task.Run(() => history.ResolveImage(item)) : Task.FromResult(item);
    }

    private void ScheduleCapture()
    {
        capture?.Dispose();
        capture = null;
        if (disposed || !historyReady || capturePending || pending == 0 || pending == observed)
            return;
        capture = UiScheduler.Current.After(ui, TimeSpan.FromMilliseconds(100), () =>
        {
            capture = null;
            _ = CaptureAsync();
        });
    }

    private async Task CaptureAsync()
    {
        if (disposed || capturePending || captureWorker is not { } worker)
            return;
        var value = pending;
        if (value == 0 || value == observed || value != GetClipboardSequenceNumber())
            return;

        capturePending = true;
        bool retry = false;
        try
        {
            var item = await worker.ReadAsync(read().CleanClipboardHistoryLinks);
            if (disposed || value != pending || value != GetClipboardSequenceNumber())
                return;
            observed = item is null ? 0 : value;
            observedAt = Environment.TickCount64;
            clearAttempts = 0;
            ScheduleClear();
            if (item is null)
                return;
            if (byHash.TryGetValue(item.Hash, out var existing))
            {
                entries.Remove(existing);
                item = item with { Id = existing.Id, Pinned = existing.Pinned };
            }
            entries.Insert(0, item);
            RemoveExpired(entries, read().ClipboardRetentionDays, DateTimeOffset.UtcNow);
            Trim();
            Changed();
        }
        catch (ExternalException)
        {
            retry = value == pending && ++attempts < 5;
        }
        catch (Exception error) { SettingsStore.Log(error); }
        finally
        {
            capturePending = false;
            if (retry || value != pending)
                ScheduleCapture();
        }
    }

    private void Trim()
    {
        var bytes = entries.Sum(entry => (long)entry.ImageLength + 2 * (entry.Text?.Length ?? 0)
            + 2 * (entry.Files?.Sum(path => path.Length) ?? 0));
        while (entries.Count > 80 || bytes > 14L * 1024 * 1024)
        {
            var index = entries.FindLastIndex(entry => !entry.Pinned);
            if (index < 0)
                break;
            var item = entries[index];
            bytes -= item.ImageLength + 2L * (item.Text?.Length ?? 0)
                + 2L * (item.Files?.Sum(path => path.Length) ?? 0);
            entries.RemoveAt(index);
        }
    }

    private void Changed()
    {
        ScheduleRetention();
        RebuildHashIndex();
        writer?.Queue(new(entries.ToArray(), deleteUnreadHistory));
        refresh?.Invoke();
    }

    private void RebuildHashIndex()
    {
        byHash.Clear();
        foreach (var item in entries)
            byHash.TryAdd(item.Hash, item);
    }

    internal static int RemoveExpired(List<ClipboardItem> items, int days, DateTimeOffset now) =>
        days <= 0 ? 0 : items.RemoveAll(item => !item.Pinned && item.Time <= now.AddDays(-days));

    internal static DateTimeOffset? RetentionDeadline(IEnumerable<ClipboardItem> items, int days)
    {
        if (days <= 0) return null;
        var oldest = items.Where(item => !item.Pinned).Select(item => (DateTimeOffset?)item.Time).Min();
        return oldest is { } time && time <= DateTimeOffset.MaxValue.AddDays(-days) ? time.ToUniversalTime().AddDays(days) : null;
    }

    private void Prune()
    {
        if (disposed || !historyReady) return;
        if (RemoveExpired(entries, read().ClipboardRetentionDays, DateTimeOffset.UtcNow) > 0)
            Changed();
        else
            ScheduleRetention();
    }

    private void ScheduleRetention()
    {
        var due = RetentionDeadline(entries, read().ClipboardRetentionDays);
        if (due == retentionDue) return;
        retention?.Dispose();
        retention = null;
        retentionDue = due;
        if (due is { } deadline)
            retention = UiScheduler.Current.At(ui, deadline, () =>
            {
                retention = null;
                retentionDue = null;
                Prune();
            });
    }

    public void SettingsChanged()
    {
        UpdateSystemSubscriptions();
        RecheckDeadlines();
    }

    private void ScheduleClear()
    {
        clear?.Dispose();
        clear = null;
        if (disposed) return;
        var minutes = read().ClipboardClearMinutes;
        if (observed != 0 && minutes > 0)
        {
            var delay = Math.Max(1, TimeSpan.FromMinutes(minutes).TotalMilliseconds - (Environment.TickCount64 - observedAt));
            QueueClear(observed, delay);
        }
    }

    private void QueueClear(uint sequence, double delay) =>
        clear = UiScheduler.Current.After(ui, TimeSpan.FromMilliseconds(delay), () => ClearObserved(sequence));

    private void UpdateSystemSubscriptions()
    {
        var settings = disposed ? null : read();
        var lockEnabled = settings?.ClipboardClearOnLock == true;
        if (watchingLock != lockEnabled)
        {
            watchingLock = lockEnabled;
            if (lockEnabled) SystemEvents.SessionSwitch += SessionSwitch;
            else SystemEvents.SessionSwitch -= SessionSwitch;
        }
        var clockEnabled = settings is { ClipboardRetentionDays: > 0 } or { ClipboardClearMinutes: > 0 };
        if (watchingClock != clockEnabled)
        {
            watchingClock = clockEnabled;
            if (clockEnabled) SystemEvents.TimeChanged += TimeChanged;
            else SystemEvents.TimeChanged -= TimeChanged;
        }
        var powerEnabled = lockEnabled || clockEnabled;
        if (watchingPower != powerEnabled)
        {
            watchingPower = powerEnabled;
            if (powerEnabled) SystemEvents.PowerModeChanged += PowerChanged;
            else SystemEvents.PowerModeChanged -= PowerChanged;
        }
    }

    private void SessionSwitch(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason == SessionSwitchReason.SessionLock)
            ui.BeginInvoke(ClearIfConfigured);
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Suspend)
            ui.BeginInvoke(ClearIfConfigured);
        else if (args.Mode == PowerModes.Resume)
            ui.BeginInvoke(RecheckDeadlines);
    }

    private void TimeChanged(object? sender, EventArgs args) => ui.BeginInvoke(RecheckDeadlines);

    private void RecheckDeadlines()
    {
        if (disposed) return;
        ScheduleClear();
        // Rearm the absolute retention deadline after a wall-clock change or resume.
        retention?.Dispose();
        retention = null;
        retentionDue = null;
        Prune();
    }

    private void ClearIfConfigured()
    {
        if (!disposed && source is not null && read().ClipboardClearOnLock)
        {
            clearAttempts = 0;
            ClearObserved(observed);
        }
    }

    private void ClearObserved(uint sequence)
    {
        clear?.Dispose();
        clear = null;
        if (disposed || source is null || sequence == 0 || sequence != observed || sequence != GetClipboardSequenceNumber())
            return;
        try
        {
            if (!OpenClipboard(source.Handle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (sequence != GetClipboardSequenceNumber())
                    return;
                if (!EmptyClipboard())
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                observed = 0;
            }
            finally { CloseClipboard(); }
        }
        catch (Win32Exception error)
        {
            if (++clearAttempts < 5)
            {
                QueueClear(sequence, 100);
            }
            else
                SettingsStore.Log(error);
        }
    }

    internal IReadOnlyList<ClipboardItem> Matches(string query) => entries
        .Where(entry => entry.Preview.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || entry.Text?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true
            || entry.Files?.Any(path => path.Contains(query, StringComparison.CurrentCultureIgnoreCase)) == true)
        .OrderByDescending(entry => entry.Pinned).ThenByDescending(entry => entry.Time).ToArray();

    internal void Open() => UtilityUi.Show(overlay, Text("FirstRunClipboard"), 640, 440, MakeHistory, value =>
    {
        overlay = value;
        if (value is null)
            refresh = null;
    });

    private FrameworkElement MakeHistory(Window window)
    {
        var root = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        var warning = UtilityUi.Text("");
        header.Children.Add(warning);
        var search = new TextBox { Style = OverlayHost.ShellStyle("ShellSearch"), Margin = new Thickness(0, 0, 0, 7), ToolTip = Text("ClipboardSearch") };
        System.Windows.Automation.AutomationProperties.SetName(search, Text("ClipboardSearch"));
        header.Children.Add(search);
        var filter = new SegmentedControl { ItemsSource = new[] { Text("ClipboardAll"), Text("ClipboardPinned"), Text("ClipboardText"), Text("ClipboardImages"), Text("ClipboardFiles") }, SelectedIndex = 0 };
        filter.SetResourceReference(FrameworkElement.MinHeightProperty, "Control.Standard");
        System.Windows.Automation.AutomationProperties.SetName(filter, Text("ClipboardFilter"));
        header.Children.Add(filter);
        var count = UtilityUi.Text("");
        header.Children.Add(count);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var commands = new WrapPanel();
        DockPanel.SetDock(commands, Dock.Bottom);
        root.Children.Add(commands);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(245), MinWidth = 125 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 120 });
        var list = new ListBox { Style = OverlayHost.ShellStyle("ShellList") };
        list.SetResourceReference(ItemsControl.ItemTemplateProperty, "Clipboard.Result");
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(list, true);
        System.Windows.Automation.AutomationProperties.SetName(list, ShellStrings.Text("ClipboardResults"));
        columns.Children.Add(list);
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center,
            Background = System.Windows.Media.Brushes.DimGray, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        System.Windows.Automation.AutomationProperties.SetName(splitter, Text("ClipboardResize"));
        Grid.SetColumn(splitter, 1);
        columns.Children.Add(splitter);
        var previewPanel = new DockPanel { Margin = new Thickness(10, 0, 0, 0) };
        var details = UtilityUi.Text("");
        DockPanel.SetDock(details, Dock.Top);
        previewPanel.Children.Add(details);
        var preview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        previewPanel.Children.Add(preview);
        Grid.SetColumn(previewPanel, 2);
        columns.Children.Add(previewPanel);
        root.Children.Add(columns);
        ClipboardItem? Selected() => (list.SelectedItem as ClipboardEntry)?.Value;
        refresh = () =>
        {
            var selected = Selected()?.Id;
            var results = Matches(search.Text).Where(item => MatchesFilter(item, filter.SelectedIndex))
                .Select(item => new ClipboardEntry((item.Pinned ? "★ " : "") + item.Preview,
                    item.Image is null ? item : item with { Image = null })).ToList();
            list.ItemsSource = results;
            list.SelectedItem = results.FirstOrDefault(item => item.Value.Id == selected) ?? results.FirstOrDefault();
            count.Text = string.Format(Text("ClipboardShowing"), results.Count, entries.Count);
            var saveWarning = SaveWarning;
            warning.Text = saveWarning ?? "";
            warning.Visibility = saveWarning is null ? Visibility.Collapsed : Visibility.Visible;
        };
        IDisposable? searchJob = null;
        search.TextChanged += (_, _) =>
        {
            searchJob?.Dispose();
            searchJob = UiScheduler.Current.After(window.Dispatcher, TimeSpan.FromMilliseconds(150),
                () => refresh?.Invoke());
        };
        window.Closed += (_, _) => searchJob?.Dispose();
        filter.SelectionChanged += (_, _) => refresh?.Invoke();
        async void UpdatePreview()
        {
            var entry = Selected();
            details.Text = entry is null ? "" : $"{ClipboardItem.KindLabel(entry.Kind)} · {entry.Time.ToLocalTime():g}";
            preview.Content = entry?.Kind switch
            {
                ClipKind.Image => new Image { Source = entry.Thumbnail },
                ClipKind.Files => PreviewText(string.Join(Environment.NewLine, entry.Files!)),
                ClipKind.Text => PreviewText(entry.Text!),
                _ => UtilityUi.Text(Text("ClipboardEmpty"))
            };
            if (entry is not { Kind: ClipKind.Image })
                return;
            try
            {
                var resolved = await ResolveImage(entry);
                var image = await Task.Run(() => ClipboardVault.Bitmap(resolved.Image!));
                if (window.IsVisible && Selected()?.Id == entry.Id)
                    preview.Content = new Image { Source = image };
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                if (window.IsVisible && Selected()?.Id == entry.Id)
                    preview.Content = UtilityUi.Text(ShellStrings.Text("ClipboardImageUnavailable"));
            }
        }
        list.SelectionChanged += (_, _) => UpdatePreview();
        async void Copy()
        {
            if (Selected() is not { } item)
                return;
            try
            {
                await CopyAsync(item);
                count.Text = Text("ClipboardCopied");
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                count.Text = ShellStrings.Text("ClipboardCopyFailed");
            }
        }
        commands.Children.Add(UtilityUi.Button(Text("Copy"), Copy));
        var saveImage = UtilityUi.Button(Text("ClipboardSaveImage"), async () =>
        {
            if (Selected() is not { Kind: ClipKind.Image } item)
                return;
            var dialog = new SaveFileDialog { FileName = Text("ClipboardImageFilename"), Filter = Text("ClipboardPngFilter") + "|*.png", DefaultExt = ".png" };
            if (dialog.ShowDialog(window) == true)
            {
                try
                {
                    var resolved = await ResolveImage(item);
                    await File.WriteAllBytesAsync(dialog.FileName, resolved.Image!);
                }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    count.Text = ShellStrings.Text("ClipboardImageUnavailable");
                }
            }
        });
        saveImage.IsEnabled = false;
        list.SelectionChanged += (_, _) => saveImage.IsEnabled = Selected()?.Kind == ClipKind.Image;
        commands.Children.Add(saveImage);
        var pin = UtilityUi.Button(Text("ClipboardPin"), () =>
        {
            if (Selected() is not { } item)
                return;
            int index = entries.FindIndex(entry => entry.Id == item.Id);
            if (index < 0)
                return;
            var current = entries[index];
            entries[index] = current with { Pinned = !current.Pinned };
            Changed();
        });
        commands.Children.Add(pin);
        var saveText = UtilityUi.Button(Text("ClipboardSaveText"), () =>
        {
            if (Selected() is not { Kind: ClipKind.Text, Text: { } text })
                return;
            var dialog = new SaveFileDialog { FileName = Text("ClipboardTextFilename"), Filter = Text("ClipboardTextFilter") + "|*.txt", DefaultExt = ".txt" };
            if (dialog.ShowDialog(window) == true)
                File.WriteAllText(dialog.FileName, text);
        });
        commands.Children.Add(saveText);
        var copyCleanLink = UtilityUi.Button(Text("ClipboardCopyCleanLink"), () =>
        {
            if (Selected()?.Text is { } text && CleanUrl.Clean(text) is { } cleaned && cleaned != text)
            {
                Clipboard.SetText(cleaned);
                count.Text = Text("ClipboardLinkCopied");
            }
        });
        commands.Children.Add(copyCleanLink);
        var send = UtilityUi.Button(Text("ClipboardSendToShelf"), async () =>
        {
            if (Selected() is not { } item)
                return;
            try { shelf?.Invoke()?.AddClip(await ResolveImage(item)); }
            catch (Exception error) { SettingsStore.Log(error); count.Text = Text("ClipboardShelfFailed"); }
        });
        if (shelf?.Invoke() is not null)
            commands.Children.Add(send);
        void UpdateActions()
        {
            var item = Selected();
            pin.IsEnabled = item is not null;
            pin.Content = item?.Pinned == true ? Text("ClipboardUnpin") : Text("ClipboardPin");
            saveText.IsEnabled = item?.Kind == ClipKind.Text;
            copyCleanLink.IsEnabled = item?.Text is { } text && CleanUrl.Clean(text) != text;
            send.IsEnabled = item is not null;
        }
        list.SelectionChanged += (_, _) => UpdateActions();
        commands.Children.Add(UtilityUi.Button(Text("ClipboardDelete"), () =>
        {
            if (Selected() is not { } item)
                return;
            entries.RemoveAll(entry => entry.Id == item.Id);
            Changed();
        }));
        commands.Children.Add(UtilityUi.Button(Text("ClipboardClearUnpinned"), () =>
        {
            if (MessageBox.Show(window, Text("ClipboardClearConfirm"), Program.AppName, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            ClearHistory(() => MessageBox.Show(window,
                Text("ClipboardClearUnreadConfirm"), Program.AppName, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        }));
        list.MouseDoubleClick += (_, _) => Copy();
        search.PreviewKeyDown += (_, keys) =>
        {
            if (keys.Key == System.Windows.Input.Key.Enter && Selected() is not null)
            {
                Copy();
                keys.Handled = true;
                return;
            }
            if (list.Items.Count == 0 || keys.Key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down))
                return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + (keys.Key == System.Windows.Input.Key.Down ? 1 : -1), 0, list.Items.Count - 1);
            list.ScrollIntoView(list.SelectedItem);
            keys.Handled = true;
        };
        window.PreviewKeyDown += (_, keys) =>
        {
            if (keys.Key == System.Windows.Input.Key.L && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                search.Focus();
                search.SelectAll();
                keys.Handled = true;
            }
        };
        window.Loaded += (_, _) => search.Focus();
        refresh();
        UpdatePreview();
        UpdateActions();
        return root;
    }

    internal void ClearHistory(Func<bool> confirmDeleteUnread)
    {
        if (ClearUnpinned(entries, hasUnreadHistory, confirmDeleteUnread))
        {
            hasUnreadHistory = false;
            deleteUnreadHistory = true;
        }
        Changed();
    }

    internal static bool ClearUnpinned(List<ClipboardItem> items, bool hasUnread, Func<bool> confirmDeleteUnread)
    {
        var deleteUnread = hasUnread && confirmDeleteUnread();
        items.RemoveAll(item => !item.Pinned);
        return deleteUnread;
    }

    private static TextBox PreviewText(string text) => new()
    {
        Text = text, IsReadOnly = true, Style = OverlayHost.ShellStyle("ShellSearch"),
        TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        AcceptsReturn = true
    };

    internal static bool MatchesFilter(ClipboardItem item, int filter) => filter switch
    {
        1 => item.Pinned,
        2 => item.Kind == ClipKind.Text,
        3 => item.Kind == ClipKind.Image,
        4 => item.Kind == ClipKind.Files,
        _ => true
    };

    internal static void PastePlain(IntPtr window)
    {
        try
        {
            if (window != IntPtr.Zero && WindowService.Foreground == window && WindowService.IsApplicationWindow(window))
                InputInjection.Text(Clipboard.GetText());
        }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(UtilityUi.Text(Text("FirstRunClipboard"), 16));
            panel.Children.Add(UtilityUi.Button(Text("ClipboardOpen"), Open));
            panel.Children.Add(UtilityUi.Button(Text("ClipboardPastePlain"), () =>
            {
                var destination = target();
                if (WindowService.Activate(destination))
                    ui.BeginInvoke(() => PastePlain(destination), DispatcherPriority.Background);
            }));
            panel.Children.Add(UtilityUi.Button(Text("ClipboardCleanCopiedLink"), () =>
            {
                var text = Clipboard.GetText();
                var clean = CleanUrl.Clean(text);
                if (clean != text)
                    Clipboard.SetText(clean);
            }));
            var settings = read();
            panel.Children.Add(UtilityUi.Toggle(Text("ClipboardClearOnLock"), settings.ClipboardClearOnLock,
                enabled => save(read() with { ClipboardClearOnLock = enabled })));
            panel.Children.Add(UtilityUi.Toggle(Text("ClipboardCleanHistoryLinks"), settings.CleanClipboardHistoryLinks,
                enabled => save(read() with { CleanClipboardHistoryLinks = enabled })));
            panel.Children.Add(UtilityUi.Text(Text("ClipboardAutoClear")));
            var minutes = new[] { 0, 1, 5, 15, 30, 60 };
            var choices = new ComboBox { ItemsSource = minutes.Select(value => value == 0 ? Text("ClipboardClearOff") : string.Format(Text("ClipboardClearMinutes"), value)),
                SelectedIndex = Array.IndexOf(minutes, settings.ClipboardClearMinutes) };
            System.Windows.Automation.AutomationProperties.SetName(choices, Text("ClipboardAutoClear"));
            choices.SelectionChanged += (_, _) =>
            {
                if (choices.SelectedIndex >= 0)
                    save(read() with { ClipboardClearMinutes = minutes[choices.SelectedIndex] });
            };
            panel.Children.Add(choices);
            panel.Children.Add(UtilityUi.Text(Text("ClipboardExpireHistory")));
            var days = new[] { 0, 1, 7, 30, 90 };
            var expiry = new ComboBox { ItemsSource = days.Select(value => value switch { 0 => Text("ClipboardNoLimit"), 1 => Text("ClipboardOneDay"), _ => string.Format(Text("ClipboardDays"), value) }),
                SelectedIndex = Array.IndexOf(days, settings.ClipboardRetentionDays) };
            System.Windows.Automation.AutomationProperties.SetName(expiry, Text("ClipboardExpireHistory"));
            expiry.SelectionChanged += (_, _) =>
            {
                if (expiry.SelectedIndex < 0)
                    return;
                var selected = days[expiry.SelectedIndex];
                save(read() with { ClipboardRetentionDays = selected });
            };
            panel.Children.Add(expiry);
            return panel;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        UpdateSystemSubscriptions();
        capture?.Dispose();
        clear?.Dispose();
        retention?.Dispose();
        capture = clear = retention = null;
        if (source is not null)
        {
            RemoveClipboardFormatListener(source.Handle);
            source.Dispose();
            source = null;
        }
        captureWorker?.Dispose();
        captureWorker = null;
        writer?.Dispose();
        writer = null;
        overlay?.Close();
    }

    private sealed record ClipboardEntry(string Label, ClipboardItem Value)
    {
        public System.Windows.Media.ImageSource? Thumbnail => Value.Thumbnail;
    }

    private readonly record struct HistorySnapshot(ClipboardItem[] Items, bool DeleteUnread);

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
}
