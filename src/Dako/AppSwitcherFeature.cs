using System;
using Dako.Motion;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.Controls;
using Dako.Material;
using Forms = System.Windows.Forms;

using static Dako.ShellStrings;

namespace Dako;

internal sealed class AppSwitcherFeature(InputHookService input, HotkeyService hotkeys,
    Func<AppSettings> readSettings, Action<AppSettings> save) : IFeature
{
    internal const string Id = "app-switcher";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private IDisposable? catalogWatch;
    private readonly Dictionary<IntPtr, SwitcherTile> tiles = new();
    private bool catalogUpdateQueued;
    private IDisposable? foregroundEvents;
    private IDisposable? altTab;
    private IDisposable? fallback;
    private Window? overlay;
    private TextBox? query;
    private ComboBox? displayFilter;
    private SwitcherGallery? items;
    private System.Drawing.Rectangle screenArea;
    private System.Drawing.Point hoverAnchor;
    private int columns = 1;
    private bool simple;
    private TextBlock? emptyResults;
    private IReadOnlyList<DesktopWindow> windows = [];
    private bool cycling;
    private bool swallowedTab;
    private bool swallowedEscape;
    private bool allowCapture;
    private bool isRunning;

    public void Start()
    {
        isRunning = true;
        foregroundEvents = WindowCatalog.WatchForeground(UpdateCapture);
        UpdateCapture(WindowService.Foreground);
        try { fallback = hotkeys.Register("switcher.open", Text("SwitcherOpen"), 3, 0x20, () => ShowPicker(WindowService.Foreground, 0)); }
        catch (Win32Exception error) { SettingsStore.Log(error); }
        UpdateHook(readSettings().SwitcherTakeover);
    }

    public void SettingsChanged() => UpdateHook(readSettings().SwitcherTakeover);

    private void UpdateHook(bool enabled)
    {
        if (enabled && altTab is null)
            altTab = input.Subscribe(Filter);
        else if (!enabled)
        {
            altTab?.Dispose();
            altTab = null;
            cycling = swallowedTab = swallowedEscape = false;
        }
    }

    private void UpdateCapture(IntPtr window)
    {
        if (overlay?.IsVisible != true)
            Volatile.Write(ref allowCapture, WindowService.IsApplicationWindow(window) && !WindowService.IsFullscreen(window));
    }

    public void Dispose()
    {
        isRunning = false;
        fallback?.Dispose();
        fallback = null;
        UpdateHook(false);
        foregroundEvents?.Dispose();
        foregroundEvents = null;
        Close();
    }

    private bool Filter(InputHookService.InputEvent key)
    {
        if ((key.Flags & 0x10) != 0)
            return false;
        var released = (key.Flags & 0x80) != 0;
        if (key.Code == 0x1B)
        {
            if (swallowedEscape)
            {
                if (released)
                    swallowedEscape = false;
                return true;
            }
            if (cycling && !released)
            {
                cycling = false;
                swallowedEscape = true;
                ui.BeginInvoke(Close, DispatcherPriority.Input);
                return true;
            }
        }
        if (key.Code == 0x09)
        {
            if (released)
            {
                var handled = swallowedTab;
                swallowedTab = false;
                return handled;
            }
            if ((key.Flags & 0x20) == 0 || InputInjection.Held(0x11) || InputInjection.Held(0x5B) ||
                InputInjection.Held(0x5C) || (!cycling && !Volatile.Read(ref allowCapture)))
                return swallowedTab;

            var current = WindowService.Foreground;
            var direction = InputInjection.Held(0x10) ? -1 : 1;
            cycling = swallowedTab = true;
            ui.BeginInvoke(() => ShowPicker(current, direction), DispatcherPriority.Input);
            return true;
        }

        if (cycling && released && key.Code is 0x12 or 0xA4 or 0xA5)
        {
            cycling = false;
            ui.BeginInvoke(() => Choose(closeWhenEmpty: true), DispatcherPriority.Input);
        }
        return false;
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var block = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            var title = new TextBlock { Text = Text("FirstRunSwitcher"), FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
            block.Children.Add(title);
            var takeover = new Toggle { Content = Text("SwitcherTakeover"),
                IsChecked = readSettings().SwitcherTakeover };
            takeover.Click += (_, _) => save(readSettings() with { SwitcherTakeover = takeover.IsChecked == true });
            var simple = new Toggle { Content = Text("SwitcherSimple"),
                IsChecked = readSettings().SwitcherSimple };
            simple.Click += (_, _) => save(readSettings() with { SwitcherSimple = simple.IsChecked == true });
            var launch = new Button
            {
                Content = Text("SwitcherOpen"),
                ToolTip = hotkeys.Describe("switcher.open")
            };
            launch.Click += (_, _) => ShowPicker(WindowService.Foreground, 0);
            block.Children.Add(takeover);
            block.Children.Add(simple);
            block.Children.Add(launch);
            return block;
        }
    }

    private void ShowPicker(IntPtr active, int direction)
    {
        if (!isRunning)
            return;
        if (overlay is not null)
        {
            Step(direction);
            return;
        }

        catalogWatch = WindowCatalog.Watch(QueueRefresh);
        windows = WindowCatalog.Snapshot();
        if (windows.Count == 0)
        {
            ClearPicker();
            return;
        }
        simple = readSettings().SwitcherSimple;
        var display = WindowService.IsApplicationWindow(active) ? Forms.Screen.FromHandle(active)
            : Forms.Screen.FromPoint(Forms.Cursor.Position);
        screenArea = display.WorkingArea;
        var popup = OverlayHost.Create(Text("FirstRunSwitcher"), true, 332, 215);
        GlassHost.Apply(popup, GlassKind.Acrylic, CornerTier.Region, 24);
        overlay = popup;
        hoverAnchor = Forms.Cursor.Position;
        popup.WindowStartupLocation = WindowStartupLocation.Manual;
        popup.Loaded += (_, _) =>
        {
            SizeToGrid();
            items?.Reveal(false);
            if (items is null) return;
            for (int i = 0; i < Math.Min(8, items.Items.Count); i++)
                if (items.Items[i] is SwitcherTile tile) tile.Enter(i);
        };
        popup.DpiChanged += (_, _) => popup.Dispatcher.BeginInvoke(() =>
        {
            if (overlay == popup)
            {
                SizeToGrid();
                items?.Reveal(false);
            }
        }, DispatcherPriority.Loaded);
        var stack = new DockPanel();
        var filters = new DockPanel { Height = 32, Margin = new Thickness(0, 0, 0, 8) };
        displayFilter = new ComboBox { MinWidth = 100, Margin = new Thickness(6, 0, 0, 0),
            Style = OverlayHost.ShellStyle("ShellCombo") };
        System.Windows.Automation.AutomationProperties.SetName(displayFilter, Text("SwitcherFilterDisplay"));
        displayFilter.Items.Add(Text("SwitcherAllDisplays"));
        foreach (var screen in Forms.Screen.AllScreens)
            displayFilter.Items.Add(screen.DeviceName);
        displayFilter.SelectedIndex = 0;
        DockPanel.SetDock(displayFilter, Dock.Right);
        filters.Children.Add(displayFilter);
        var search = new SearchField(Text("SwitcherSearch")) { Height = 32 };
        query = search.Editor;
        filters.Children.Add(search);
        DockPanel.SetDock(filters, Dock.Top);
        stack.Children.Add(filters);

        items = new SwitcherGallery();
        System.Windows.Automation.AutomationProperties.SetName(items, Text("SwitcherMatching"));
        emptyResults = new TextBlock { Text = Text("SwitcherEmpty"), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        emptyResults.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(emptyResults, System.Windows.Automation.AutomationLiveSetting.Polite);
        var grid = new Grid();
        grid.Children.Add(items);
        grid.Children.Add(emptyResults);
        stack.Children.Add(grid);
        items.MouseMove += (_, mouse) =>
        {
            var location = Forms.Cursor.Position;
            var dpi = VisualTreeHelper.GetDpi(popup);
            double dx = (location.X - hoverAnchor.X) / dpi.DpiScaleX;
            double dy = (location.Y - hoverAnchor.Y) / dpi.DpiScaleY;
            if (dx * dx + dy * dy <= 16) return;
            if (mouse.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(items, source) is SwitcherTile card)
                items.SelectedItem = card;
        };
        items.PreviewMouseUp += (_, mouse) =>
        {
            if (mouse.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(items, source) is not SwitcherTile card) return;
            if (mouse.ChangedButton == MouseButton.Middle)
            {
                mouse.Handled = true;
                RequestClose(card.Entry);
            }
            else if (mouse.ChangedButton == MouseButton.Left && !SwitcherTile.IsCloseButton(source, card) &&
                ReferenceEquals(items.SelectedItem, card))
            {
                mouse.Handled = true;
                Choose();
            }
        };
        query.TextChanged += (_, _) => Populate(active);
        displayFilter.SelectionChanged += (_, _) => Populate(active);
        overlay.Content = new GlassSurface { CornerRadius = new CornerRadius(24), Padding = new Thickness(15, 15, 15, 9), Child = stack };
        overlay.PreviewKeyDown += (_, key) =>
        {
            if (key.Key == Key.Escape) Close();
            else if (key.Key == Key.Enter && displayFilter?.IsKeyboardFocusWithin != true) Choose();
            else if (key.Key == Key.F6)
            {
                if (displayFilter?.IsKeyboardFocusWithin == true) query?.Focus();
                else displayFilter?.Focus();
            }
            else if (!cycling && key.Key == Key.Tab && displayFilter?.IsKeyboardFocusWithin != true)
                Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            else if ((key.Key == Key.Oem3 || key.SystemKey == Key.Oem3) &&
                displayFilter?.IsKeyboardFocusWithin != true && string.IsNullOrEmpty(query?.Text))
                StepApplication(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            else if ((key.Key == Key.Q && query?.IsKeyboardFocusWithin != true || key.SystemKey == Key.Q) &&
                items?.SelectedItem is SwitcherTile tile)
                RequestClose(tile.Entry);
            else if (displayFilter?.IsKeyboardFocusWithin != true && key.Key is Key.Up or Key.Down)
                MoveRow(key.Key == Key.Down ? 1 : -1);
            else if (displayFilter?.IsKeyboardFocusWithin != true && key.Key is Key.Left or Key.Right &&
                (query?.IsKeyboardFocusWithin != true || string.IsNullOrEmpty(query.Text)))
                Step(key.Key == Key.Right ? 1 : -1);
            else return;
            key.Handled = true;
        };
        popup.Deactivated += (_, _) =>
        {
            if (overlay == popup)
                Close();
        };
        popup.Closing += (_, _) =>
        {
            if (overlay == popup)
                ClearPicker();
        };
        popup.Closed += (_, _) =>
        {
            if (isRunning)
                UpdateCapture(WindowService.Foreground);
        };
        Populate(active);
        if (direction != 0)
            Step(direction);
        popup.Show();
        if (overlay != popup)
            return;
        popup.Activate();
        query?.Focus();
        items?.Reveal(false);
    }

    private void SizeToGrid()
    {
        if (overlay is null || items is null) return;
        var dpi = VisualTreeHelper.GetDpi(overlay);
        double areaWidth = screenArea.Width / dpi.DpiScaleX;
        double areaHeight = screenArea.Height / dpi.DpiScaleY;
        const double gap = SwitcherTile.Gap;
        const double sidePadding = 16;
        const double verticalPadding = 26;
        const double filterHeight = 40;
        var count = Math.Max(1, items.Items.Count);
        double nominalWidth = simple ? SwitcherTile.IconWidth : SwitcherTile.PreviewWidth;
        double maxGridWidth = areaWidth * .90 - sidePadding * 2;
        double cardWidth = Math.Max(1, Math.Min(nominalWidth, maxGridWidth - gap));
        double cardHeight = simple ? SwitcherTile.IconHeight : SwitcherTile.PreviewHeight;
        int fit = Math.Max(1, (int)(maxGridWidth / (cardWidth + gap)));
        int packed = Math.Min(count, fit);
        int rows = (count + packed - 1) / packed;
        columns = (count + rows - 1) / rows;
        foreach (SwitcherTile card in items.Items) card.Width = cardWidth;
        // Give the wrap panel the chosen column count while centering it in the minimum-width panel.
        items.Width = columns * (cardWidth + gap);
        int visibleRows = Math.Clamp((int)((areaHeight * .85 - filterHeight - verticalPadding) / (cardHeight + gap)), 1, rows);
        overlay.Width = Math.Min(areaWidth * .90, Math.Max(272, items.Width + sidePadding * 2));
        overlay.Height = Math.Min(areaHeight, visibleRows * (cardHeight + gap) + verticalPadding + filterHeight);
        int top = Math.Max(0, (int)((screenArea.Height - overlay.Height * dpi.DpiScaleY) / 2));
        OverlayHost.Position(overlay, screenArea, true, gap: top);
    }

    private void QueueRefresh()
    {
        if (catalogUpdateQueued || overlay is not { } popup)
            return;
        catalogUpdateQueued = true;
        ui.InvokeAsync(() =>
        {
            catalogUpdateQueued = false;
            if (overlay != popup)
                return;
            windows = WindowCatalog.Snapshot();
            Populate(IntPtr.Zero);
        }, DispatcherPriority.Background);
    }

    private void Populate(IntPtr active)
    {
        if (items is null)
            return;
        var previous = (items.SelectedItem as SwitcherTile)?.Entry;
        var search = query?.Text.Trim() ?? string.Empty;
        var selectedDisplay = displayFilter?.SelectedIndex > 0 ? displayFilter.SelectedItem as string : null;
        var alive = windows.Select(window => window.Handle).ToHashSet();
        foreach (var handle in tiles.Keys.Where(handle => !alive.Contains(handle)).ToArray())
        {
            var ended = tiles[handle];
            tiles.Remove(handle);
            if (!items.Items.Contains(ended) || !ended.IsVisible || Theme.Environment.Motion == MotionLevel.Off ||
                Theme.Environment.ContrastActive) continue;
            var currentGallery = items;
            ended.Exit(() => FinishTileExit(currentGallery, ended));
        }
        var desired = new List<SwitcherTile>();
        foreach (var window in windows)
        {
            if (tiles.TryGetValue(window.Handle, out var item) && item.Entry.ProcessId != window.ProcessId)
            {
                tiles.Remove(window.Handle);
                item = null;
            }
            var executable = item?.ApplicationKey ?? WindowAppInfo.Executable(window.ProcessId);
            var name = System.IO.Path.GetFileNameWithoutExtension(executable);
            if (selectedDisplay is not null && Forms.Screen.FromHandle(window.Handle).DeviceName != selectedDisplay)
                continue;
            if (!window.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase) &&
                !(name?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false))
                continue;
            if (item is null)
                tiles[window.Handle] = item = new SwitcherTile(window, executable, WindowAppInfo.Icon(executable), simple, RequestClose);
            else
                item.Update(window);
            desired.Add(item);
        }

        var visible = desired.ToHashSet();
        for (var index = items.Items.Count - 1; index >= 0; index--)
            if (items.Items[index] is SwitcherTile tile && !tile.Departing && !visible.Contains(tile))
                items.Items.RemoveAt(index);
        for (var index = 0; index < desired.Count && !items.Items.OfType<SwitcherTile>().Any(tile => tile.Departing); index++)
        {
            if (index < items.Items.Count && ReferenceEquals(items.Items[index], desired[index]))
                continue;
            var oldIndex = items.Items.IndexOf(desired[index]);
            if (oldIndex >= 0)
                items.Items.RemoveAt(oldIndex);
            items.Items.Insert(index, desired[index]);
        }
        items.SelectedItem = desired.FirstOrDefault(tile => previous is null ? tile.Entry.Handle == active :
            tile.Entry.Handle == previous.Handle && tile.Entry.ProcessId == previous.ProcessId) ?? desired.FirstOrDefault();
        SizeToGrid();
        items.Reveal(false);
        if (emptyResults is not null)
            emptyResults.Visibility = items.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FinishTileExit(SwitcherGallery gallery, SwitcherTile tile)
    {
        if (!ReferenceEquals(items, gallery)) return;
        var siblings = gallery.Items.OfType<SwitcherTile>().Where(item => item != tile && item.IsLoaded)
            .ToDictionary(item => item, item => item.TranslatePoint(new Point(), gallery));
        gallery.Items.Remove(tile);
        Populate(IntPtr.Zero);
        gallery.UpdateLayout();
        foreach (var (item, before) in siblings)
            if (gallery.IsAncestorOf(item)) item.MoveFrom(before - item.TranslatePoint(new Point(), gallery));
    }

    private void Step(int direction)
    {
        if (items is null || items.Items.Count == 0 || direction == 0)
            return;
        int next = items.SelectedIndex + direction;
        items.Select((next + items.Items.Count) % items.Items.Count, next < 0 || next >= items.Items.Count);
        hoverAnchor = Forms.Cursor.Position;
        items.Reveal(true);
    }

    private void MoveRow(int direction)
    {
        if (items is null || items.Items.Count == 0) return;
        int index = items.SelectedIndex;
        int row = index / columns + direction;
        if (row < 0 || row * columns >= items.Items.Count) return;
        items.SelectedIndex = Math.Min(items.Items.Count - 1, index + direction * columns);
        hoverAnchor = Forms.Cursor.Position;
        items.Reveal(true);
    }

    private void StepApplication(int direction)
    {
        if (items?.SelectedItem is not SwitcherTile selected) return;
        int index = items.SelectedIndex;
        for (int offset = 1; offset < items.Items.Count; offset++)
        {
            int next = (index + direction * offset + items.Items.Count) % items.Items.Count;
            if (items.Items[next] is not SwitcherTile tile) continue;
            bool sameApplication = selected.ApplicationKey is { } key
                ? string.Equals(key, tile.ApplicationKey, StringComparison.OrdinalIgnoreCase)
                : selected.Entry.ProcessId == tile.Entry.ProcessId;
            if (!sameApplication) continue;
            items.Select(next);
            hoverAnchor = Forms.Cursor.Position;
            items.Reveal(true);
            return;
        }
    }

    private static void RequestClose(DesktopWindow window)
    {
        if (WindowService.ProcessId(window.Handle) == window.ProcessId)
            WindowService.Close(window.Handle);
    }

    private void Choose(bool closeWhenEmpty = false)
    {
        var window = (items?.SelectedItem as SwitcherTile)?.Entry;
        if (window is null)
        {
            if (closeWhenEmpty)
                Close();
            return;
        }
        Close();
        if (WindowService.ProcessId(window.Handle) == window.ProcessId)
            WindowService.Activate(window.Handle);
    }

    private void Close()
    {
        var current = overlay;
        ClearPicker();
        current?.Close();
    }

    private void ClearPicker()
    {
        catalogWatch?.Dispose();
        catalogWatch = null;
        tiles.Clear();
        catalogUpdateQueued = false;
        overlay = null;
        items = null;
        query = null;
        displayFilter = null;
        emptyResults = null;
        windows = [];
    }

}
