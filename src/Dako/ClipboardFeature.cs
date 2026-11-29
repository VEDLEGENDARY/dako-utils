using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dako;

internal sealed class ClipboardFeature(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save,
    Func<IntPtr> target, Func<ShelfFeature?>? shelf = null) : IFeature
{
    internal const string Id = "clipboard-history";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer clear = new();
    private readonly DispatcherTimer capture = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer persist = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer retention = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly List<IDisposable> shortcuts = [];
    private List<ClipboardItem> entries = [];
    private HwndSource? source;
    private Window? overlay;
    private Action? refresh;
    private uint observed;
    private long observedAt;
    private int clearAttempts;
    private uint pending;
    private int attempts;
    private bool dirty;
    private int saveAttempts;

    public void Start()
    {
        try { entries = ClipboardVault.Load(); }
        catch (Exception error) { SettingsStore.Log(error); }
        source = new HwndSource(new HwndSourceParameters("Dako Clipboard") { ParentWindow = new IntPtr(-3) });
        source.AddHook(ClipboardMessage);
        if (!AddClipboardFormatListener(source.Handle))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        capture.Tick += Capture;
        clear.Tick += OnClearTick;
        persist.Tick += OnPersistTick;
        retention.Tick += Prune;
        retention.Start();
        Prune(null, EventArgs.Empty);
        SystemEvents.SessionSwitch += SessionSwitch;
        SystemEvents.PowerModeChanged += PowerChanged;
        shortcuts.Add(hotkeys.Register("clipboard.open", "Open Clipboard History", 3, 0x48, Open));
        shortcuts.Add(hotkeys.Register("clipboard.plain", "Paste as Plain Text", 3, 0x50,
            () => PastePlain(WindowService.Foreground)));
    }

    private IntPtr ClipboardMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x031D)
            return IntPtr.Zero;
        pending = GetClipboardSequenceNumber();
        attempts = 0;
        capture.Stop();
        capture.Start();
        return IntPtr.Zero;
    }

    private void Capture(object? sender, EventArgs args)
    {
        if (pending == 0 || pending == observed || pending != GetClipboardSequenceNumber())
        {
            capture.Stop();
            return;
        }

        try
        {
            var item = ClipboardVault.Capture();
            var value = pending;
            if (value != GetClipboardSequenceNumber())
            {
                capture.Stop();
                return;
            }
            capture.Stop();
            observed = item is null ? 0 : value;
            observedAt = Environment.TickCount64;
            clearAttempts = 0;
            ScheduleClear();
            if (item is null)
                return;
            if (read().CleanClipboardHistoryLinks && item.Kind == ClipKind.Text && item.Text is { } text)
                item = item with { Text = CleanUrl.Clean(text) };
            var existing = entries.Find(entry => entry.Matches(item));
            if (existing is not null)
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
            if (++attempts >= 5)
                capture.Stop();
        }
        catch (Exception error)
        {
            capture.Stop();
            SettingsStore.Log(error);
        }
    }

    private void Trim()
    {
        var bytes = entries.Sum(entry => (long)(entry.Image?.Length ?? 0) + 2 * (entry.Text?.Length ?? 0)
            + 2 * (entry.Files?.Sum(path => path.Length) ?? 0));
        while (entries.Count > 80 || bytes > 14L * 1024 * 1024)
        {
            var index = entries.FindLastIndex(entry => !entry.Pinned);
            if (index < 0)
                break;
            var item = entries[index];
            bytes -= (item.Image?.Length ?? 0) + 2L * (item.Text?.Length ?? 0)
                + 2L * (item.Files?.Sum(path => path.Length) ?? 0);
            entries.RemoveAt(index);
        }
    }

    private void Changed()
    {
        dirty = true;
        saveAttempts = 0;
        persist.Stop();
        persist.Interval = TimeSpan.FromMilliseconds(500);
        persist.Start();
        refresh?.Invoke();
    }

    internal static int RemoveExpired(List<ClipboardItem> items, int days, DateTimeOffset now) =>
        days <= 0 ? 0 : items.RemoveAll(item => !item.Pinned && item.Time < now.AddDays(-days));

    private void Prune(object? sender, EventArgs args)
    {
        if (RemoveExpired(entries, read().ClipboardRetentionDays, DateTimeOffset.UtcNow) > 0)
            Changed();
    }

    private void OnPersistTick(object? sender, EventArgs args) => Flush(retry: true);

    private void OnClearTick(object? sender, EventArgs args) => ClearObserved();

    private void Flush(bool retry = false)
    {
        persist.Stop();
        if (!dirty)
            return;
        try
        {
            ClipboardVault.Save(entries);
            dirty = false;
            saveAttempts = 0;
        }
        catch (Exception error) when (retry && (error is IOException or UnauthorizedAccessException) && ++saveAttempts <= 3)
        {
            persist.Interval = TimeSpan.FromSeconds(1 << (saveAttempts - 1));
            persist.Start();
        }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    public void SettingsChanged() => ScheduleClear();

    private void ScheduleClear()
    {
        clear.Stop();
        var minutes = read().ClipboardClearMinutes;
        if (observed != 0 && minutes > 0)
        {
            clear.Interval = TimeSpan.FromMilliseconds(Math.Max(1,
                TimeSpan.FromMinutes(minutes).TotalMilliseconds - (Environment.TickCount64 - observedAt)));
            clear.Start();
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
    }

    private void ClearIfConfigured()
    {
        if (source is not null && read().ClipboardClearOnLock)
        {
            clearAttempts = 0;
            ClearObserved();
        }
    }

    private void ClearObserved()
    {
        clear.Stop();
        if (source is null || observed == 0 || observed != GetClipboardSequenceNumber())
            return;
        try
        {
            if (!OpenClipboard(source.Handle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (observed != GetClipboardSequenceNumber())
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
                clear.Interval = TimeSpan.FromMilliseconds(100);
                clear.Start();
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

    internal void Open() => UtilityUi.Show(overlay, "Clipboard History", 640, 440, MakeHistory, value =>
    {
        overlay = value;
        if (value is null)
            refresh = null;
    });

    private FrameworkElement MakeHistory(Window window)
    {
        var root = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        var search = new TextBox { Style = OverlayHost.ShellStyle("ShellSearch"), Margin = new Thickness(0, 0, 0, 7), ToolTip = "Search clipboard history" };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search clipboard history");
        header.Children.Add(search);
        var filter = new ComboBox { ItemsSource = new[] { "All clips", "Pinned", "Text", "Images", "Files" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(filter, "Clipboard history filter");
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
        var list = new ListBox { DisplayMemberPath = nameof(ClipboardEntry.Label), Style = OverlayHost.ShellStyle("ShellList") };
        columns.Children.Add(list);
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center,
            Background = System.Windows.Media.Brushes.DimGray, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        System.Windows.Automation.AutomationProperties.SetName(splitter, "Resize clips and preview");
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
                .Select(item => new ClipboardEntry((item.Pinned ? "★ " : "") + item.Preview, item)).ToList();
            list.ItemsSource = results;
            list.SelectedItem = results.FirstOrDefault(item => item.Value.Id == selected) ?? results.FirstOrDefault();
            count.Text = $"Showing {results.Count} of {entries.Count} clips";
        };
        search.TextChanged += (_, _) => refresh?.Invoke();
        filter.SelectionChanged += (_, _) => refresh?.Invoke();
        void UpdatePreview()
        {
            var entry = Selected();
            details.Text = entry is null ? "" : $"{entry.Kind} · {entry.Time.ToLocalTime():g}";
            preview.Content = entry?.Kind switch
            {
                ClipKind.Image => new Image { Source = ClipboardVault.Bitmap(entry.Image!) },
                ClipKind.Files => PreviewText(string.Join(Environment.NewLine, entry.Files!)),
                ClipKind.Text => PreviewText(entry.Text!),
                _ => UtilityUi.Text("No matching clipboard entries.")
            };
        }
        list.SelectionChanged += (_, _) => UpdatePreview();
        void Copy()
        {
            if (Selected() is { } item)
            {
                ClipboardVault.Copy(item);
                count.Text = "Copied to clipboard";
            }
        }
        commands.Children.Add(UtilityUi.Button("Copy", Copy));
        var saveImage = UtilityUi.Button("Save Image…", () =>
        {
            if (Selected() is not { Kind: ClipKind.Image, Image: { } bytes })
                return;
            var dialog = new SaveFileDialog { FileName = "Clipboard Image", Filter = "PNG image|*.png", DefaultExt = ".png" };
            if (dialog.ShowDialog(window) == true)
            {
                var image = ClipboardVault.Bitmap(bytes);
                using var stream = File.Create(dialog.FileName);
                ScreenCapture.WritePng(image, stream);
            }
        });
        saveImage.IsEnabled = false;
        list.SelectionChanged += (_, _) => saveImage.IsEnabled = Selected()?.Kind == ClipKind.Image;
        commands.Children.Add(saveImage);
        var pin = UtilityUi.Button("Pin Clip", () =>
        {
            if (Selected() is not { } item)
                return;
            entries[entries.FindIndex(entry => entry.Id == item.Id)] = item with { Pinned = !item.Pinned };
            Changed();
        });
        commands.Children.Add(pin);
        var saveText = UtilityUi.Button("Save Text…", () =>
        {
            if (Selected() is not { Kind: ClipKind.Text, Text: { } text })
                return;
            var dialog = new SaveFileDialog { FileName = "Clipboard Text", Filter = "Text file|*.txt", DefaultExt = ".txt" };
            if (dialog.ShowDialog(window) == true)
                File.WriteAllText(dialog.FileName, text);
        });
        commands.Children.Add(saveText);
        var copyCleanLink = UtilityUi.Button("Copy Clean Link", () =>
        {
            if (Selected()?.Text is { } text && CleanUrl.Clean(text) is { } cleaned && cleaned != text)
            {
                Clipboard.SetText(cleaned);
                count.Text = "Copied link without tracking parameters";
            }
        });
        commands.Children.Add(copyCleanLink);
        var send = UtilityUi.Button("Send to Shelf", () =>
        {
            if (Selected() is { } item)
                shelf?.Invoke()?.AddClip(item);
        });
        if (shelf?.Invoke() is not null)
            commands.Children.Add(send);
        void UpdateActions()
        {
            var item = Selected();
            pin.IsEnabled = item is not null;
            pin.Content = item?.Pinned == true ? "Unpin Clip" : "Pin Clip";
            saveText.IsEnabled = item?.Kind == ClipKind.Text;
            copyCleanLink.IsEnabled = item?.Text is { } text && CleanUrl.Clean(text) != text;
            send.IsEnabled = item is not null;
        }
        list.SelectionChanged += (_, _) => UpdateActions();
        commands.Children.Add(UtilityUi.Button("Delete", () =>
        {
            if (Selected() is not { } item)
                return;
            entries.RemoveAll(entry => entry.Id == item.Id);
            Changed();
        }));
        commands.Children.Add(UtilityUi.Button("Clear Unpinned", () =>
        {
            if (MessageBox.Show(window, "Delete all unpinned clipboard entries?", Program.AppName, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            entries.RemoveAll(entry => !entry.Pinned);
            Changed();
        }));
        list.MouseDoubleClick += (_, _) => Copy();
        search.PreviewKeyDown += (_, keys) =>
        {
            if (keys.Key == System.Windows.Input.Key.Enter && Selected() is not null)
            {
                try { Copy(); }
                catch (ExternalException) { count.Text = "Clipboard is busy. Try copying again."; }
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
            panel.Children.Add(UtilityUi.Text("Clipboard History", 16));
            panel.Children.Add(UtilityUi.Button("Open Clipboard History", Open));
            panel.Children.Add(UtilityUi.Button("Paste as Plain Text", () =>
            {
                var destination = target();
                if (WindowService.Activate(destination))
                    ui.BeginInvoke(() => PastePlain(destination), DispatcherPriority.Background);
            }));
            panel.Children.Add(UtilityUi.Button("Clean Copied Link", () =>
            {
                var text = Clipboard.GetText();
                var clean = CleanUrl.Clean(text);
                if (clean != text)
                    Clipboard.SetText(clean);
            }));
            var settings = read();
            panel.Children.Add(UtilityUi.Toggle("Clear clipboard on lock or sleep", settings.ClipboardClearOnLock,
                enabled => save(read() with { ClipboardClearOnLock = enabled })));
            panel.Children.Add(UtilityUi.Toggle("Remove tracking from links saved to history", settings.CleanClipboardHistoryLinks,
                enabled => save(read() with { CleanClipboardHistoryLinks = enabled })));
            panel.Children.Add(UtilityUi.Text("Auto-clear clipboard"));
            var minutes = new[] { 0, 1, 5, 15, 30, 60 };
            var choices = new ComboBox { ItemsSource = minutes.Select(value => value == 0 ? "Off" : $"{value} min"),
                SelectedIndex = Array.IndexOf(minutes, settings.ClipboardClearMinutes) };
            choices.SelectionChanged += (_, _) =>
            {
                if (choices.SelectedIndex >= 0)
                    save(read() with { ClipboardClearMinutes = minutes[choices.SelectedIndex] });
            };
            panel.Children.Add(choices);
            panel.Children.Add(UtilityUi.Text("Delete unpinned history after"));
            var days = new[] { 0, 1, 7, 30, 90 };
            var expiry = new ComboBox { ItemsSource = days.Select(value => value == 0 ? "No age limit" : $"{value} days"),
                SelectedIndex = Array.IndexOf(days, settings.ClipboardRetentionDays) };
            System.Windows.Automation.AutomationProperties.SetName(expiry, "Keep unpinned clipboard history");
            expiry.SelectionChanged += (_, _) =>
            {
                if (expiry.SelectedIndex < 0)
                    return;
                var selected = days[expiry.SelectedIndex];
                save(read() with { ClipboardRetentionDays = selected });
                if (read().ClipboardRetentionDays == selected)
                    Prune(null, EventArgs.Empty);
            };
            panel.Children.Add(expiry);
            return panel;
        }
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= SessionSwitch;
        SystemEvents.PowerModeChanged -= PowerChanged;
        capture.Stop();
        capture.Tick -= Capture;
        clear.Stop();
        clear.Tick -= OnClearTick;
        persist.Tick -= OnPersistTick;
        retention.Stop();
        retention.Tick -= Prune;
        Flush();
        overlay?.Close();
        if (source is not null)
        {
            RemoveClipboardFormatListener(source.Handle);
            source.Dispose();
            source = null;
        }
        foreach (var shortcut in shortcuts)
            shortcut.Dispose();
        shortcuts.Clear();
    }

    private sealed record ClipboardEntry(string Label, ClipboardItem Value);

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
}
