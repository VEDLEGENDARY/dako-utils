using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Dako;

internal enum QuickSurface { Command, Panel, Radial }

internal enum QuickCategory { All, Tools, Apps, Windows, Files, Clipboard, Snippets, Emoji, Shortcuts, Calculations, Menus }
internal sealed record QuickAction(string Label, Action Run, string Search = "", QuickCategory Category = QuickCategory.Tools);

internal sealed class QuickToolsFeature(QuickSurface surface, HotkeyService hotkeys, Func<AppSettings> settings, Action<AppSettings> save,
    Func<ClipboardFeature?> history, Func<IReadOnlyList<QuickAction>> tools, Func<IntPtr>? previousWindow = null) : IFeature
{
    internal static string Id(QuickSurface surface) => surface switch
    {
        QuickSurface.Command => "command-bar",
        QuickSurface.Panel => "quick-panel",
        _ => "radial-menu"
    };

    internal static string Title(QuickSurface surface) => surface switch
    {
        QuickSurface.Command => "Command Bar",
        QuickSurface.Panel => "Quick Panel",
        _ => "Radial Menu"
    };

    private Window? overlay;
    private Window? shortcutEditor;
    private Window? radialEditor;
    private IDisposable? shortcut;

    public void Start()
    {
        var key = surface == QuickSurface.Command ? 0x42u : surface == QuickSurface.Panel ? 0x56u : 0x52u;
        shortcut = hotkeys.Register(Id(surface) + ".open", "Open " + Title(surface), 3, key, Open);
    }

    public void Dispose()
    {
        overlay?.Close();
        shortcutEditor?.Close();
        radialEditor?.Close();
        shortcut?.Dispose();
        shortcut = null;
    }
    public FrameworkElement SettingsView
    {
        get
        {
            var open = UtilityUi.Button("Open " + Title(surface), Open);
            if (surface == QuickSurface.Command)
            {
                var controls = new StackPanel();
                controls.Children.Add(open);
                controls.Children.Add(UtilityUi.Toggle("Start with just the search field", settings().CommandBarCompact,
                    value => save(settings() with { CommandBarCompact = value })));
                return controls;
            }
            if (surface != QuickSurface.Radial)
                return open;
            var panel = new StackPanel();
            panel.Children.Add(open);
            panel.Children.Add(UtilityUi.Button("Manage radial profiles", () =>
                UtilityUi.Show(radialEditor, "Radial Profiles", 480, 355,
                    _ => RadialProfiles.Build(settings, save, AvailableTools()), value => radialEditor = value)));
            return panel;
        }
    }

    internal void Open()
    {
        if (overlay is not null)
        {
            overlay.Activate();
            return;
        }

        var radial = surface == QuickSurface.Radial;
        var command = surface == QuickSurface.Command;
        var cursor = Forms.Cursor.Position;
        var target = WindowService.Foreground;
        if (command && !WindowService.IsApplicationWindow(target))
            target = previousWindow?.Invoke() ?? IntPtr.Zero;
        if (command)
        {
            var picker = OverlayHost.Create(Title(surface), true, 560, 50, layered: true);
            var view = new CommandBarView(settings().CommandBarCompact);
            ConfigureCommand(picker, view, target);
            overlay = picker;
            picker.Closed += (_, _) => overlay = null;
            view.Present(picker, cursor);
            return;
        }
        var window = UtilityUi.Show(null, Title(surface), radial ? 400 : 565, radial ? 400 : 310,
            owner => radial ? BuildRadial(owner) : BuildQuickPanel(owner), result => overlay = result, chrome: !radial);
        if (radial)
        {
            var work = Forms.Screen.FromPoint(cursor).WorkingArea;
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
            OverlayHost.Position(window, new System.Drawing.Rectangle(work.X, Math.Clamp(cursor.Y - (int)(200 * dpi.DpiScaleY),
                work.Top, Math.Max(work.Top, work.Bottom - (int)(400 * dpi.DpiScaleY))), work.Width, work.Height),
                true, cursor.X, 0);
        }
    }

    private IReadOnlyList<QuickAction> AvailableTools() =>
        tools().Where(tool => tool.Label != Title(surface)).Concat([
            new("Toggle Dark Appearance", QuickToggles.ToggleTheme),
            new("Show or Hide Desktop Icons", QuickToggles.ToggleDesktopIcons),
            new("Lock Screen", QuickToggles.Lock),
            new("Empty Recycle Bin", QuickToggles.EmptyRecycleBin),
            new("Open File Explorer", () => UtilityUi.ShellOpen("explorer.exe")),
        ]).ToArray();

    private FrameworkElement BuildRadial(Window window)
    {
        var canvas = new Canvas { Width = 400, Height = 400, Background = System.Windows.Media.Brushes.Transparent };
        var ring = new System.Windows.Shapes.Ellipse
        {
            Width = 350, Height = 350, Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(17, 18, 21)),
            Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 74, 88)), StrokeThickness = 1.5
        };
        Canvas.SetLeft(ring, 25);
        Canvas.SetTop(ring, 25);
        canvas.Children.Add(ring);
        var current = settings();
        var tools = AvailableTools();
        var profile = current.RadialProfiles.FirstOrDefault(item => item.Id == current.ActiveRadialProfile);
        var customItems = profile is null ? Array.Empty<QuickAction>() : RadialProfiles.Resolve(profile, tools, current.CommandShortcuts);
        var toolItems = customItems.Length > 0 ? customItems.ToList() : OrderFavorites(tools, current.QuickPanelFavorites).ToList();
        var shortcuts = current.CommandShortcuts
            .Select(item => new QuickAction(item.Name, item.Open, item.Target, QuickCategory.Shortcuts)).ToArray();
        var slots = new List<Button>();
        var page = 0;
        var inShortcuts = false;
        const int pageSize = 8;
        if (customItems.Length == 0 && shortcuts.Length > 0)
            toolItems.Insert(Math.Min(6, toolItems.Count), new QuickAction("Shortcuts", () =>
            {
                inShortcuts = true;
                page = 0;
                RenderWheel(focus: true);
            }, Category: QuickCategory.Shortcuts));

        void RenderWheel(bool focus)
        {
            while (canvas.Children.Count > 1)
                canvas.Children.RemoveAt(canvas.Children.Count - 1);
            slots.Clear();

            IReadOnlyList<QuickAction> available = inShortcuts ? shortcuts : toolItems;
            var items = available.Skip(page * pageSize).Take(pageSize).ToArray();
            for (var index = 0; index < items.Length; index++)
            {
                var action = items[index];
                var angle = -Math.PI / 2 + 2 * Math.PI * index / items.Length;
                var button = UtilityUi.Button(action.Label, () =>
                {
                    if (!inShortcuts && action.Category == QuickCategory.Shortcuts)
                        action.Run();
                    else
                        Execute(window, action);
                });
                button.Content = new TextBlock
                {
                    Text = action.Label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
                };
                button.Width = 104;
                button.Height = 48;
                System.Windows.Automation.AutomationProperties.SetName(button, action.Label);
                Canvas.SetLeft(button, 200 + Math.Cos(angle) * 130 - 52);
                Canvas.SetTop(button, 200 + Math.Sin(angle) * 130 - 24);
                canvas.Children.Add(button);
                slots.Add(button);
            }

            var controls = new StackPanel { Width = 112 };
            Canvas.SetLeft(controls, 144);
            Canvas.SetTop(controls, available.Count > pageSize ? 163 : 182);
            controls.Children.Add(UtilityUi.Button(inShortcuts ? "Back to Tools" : "Close", () =>
            {
                if (!inShortcuts)
                {
                    window.Close();
                    return;
                }
                inShortcuts = false;
                page = 0;
                RenderWheel(focus: true);
            }));
            if (available.Count > pageSize)
            {
                var pages = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                var previous = UtilityUi.Button("‹", () => ChangePage(-1));
                var next = UtilityUi.Button("›", () => ChangePage(1));
                System.Windows.Automation.AutomationProperties.SetName(previous, "Previous radial page");
                System.Windows.Automation.AutomationProperties.SetName(next, "Next radial page");
                previous.IsEnabled = page > 0;
                next.IsEnabled = (page + 1) * pageSize < available.Count;
                pages.Children.Add(previous);
                pages.Children.Add(next);
                controls.Children.Add(pages);
            }
            canvas.Children.Add(controls);
            if (focus)
                slots.FirstOrDefault()?.Focus();
        }

        void ChangePage(int direction)
        {
            var count = inShortcuts ? shortcuts.Length : toolItems.Count;
            var nextPage = Math.Clamp(page + direction, 0, Math.Max(0, (count - 1) / pageSize));
            if (nextPage == page)
                return;
            page = nextPage;
            RenderWheel(focus: true);
        }

        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is Key.PageUp or Key.PageDown)
                ChangePage(args.Key == Key.PageUp ? -1 : 1);
            else if (slots.Count > 0 && args.Key is Key.Right or Key.Left or Key.Up or Key.Down)
            {
                var selected = slots.FindIndex(button => button.IsKeyboardFocused);
                var direction = args.Key is Key.Right or Key.Down ? 1 : -1;
                slots[selected < 0 ? (direction > 0 ? 0 : slots.Count - 1)
                    : (selected + direction + slots.Count) % slots.Count].Focus();
            }
            else
                return;
            args.Handled = true;
        };
        RenderWheel(focus: false);
        return canvas;
    }

    private FrameworkElement BuildQuickPanel(Window window)
    {
        var root = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        var search = new TextBox { Style = OverlayHost.ShellStyle("ShellSearch"), Margin = new Thickness(0, 4, 0, 9),
            ToolTip = "Search tools" };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search tools");
        header.Children.Add(search);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var resultCount = UtilityUi.Text("");
        resultCount.Foreground = System.Windows.Media.Brushes.Silver;
        header.Children.Add(resultCount);
        var list = new ListBox { DisplayMemberPath = nameof(QuickAction.Label), Style = OverlayHost.ShellStyle("ShellList") };
        root.Children.Add(list);
        var tools = AvailableTools();
        var favorite = UtilityUi.Button("Pin as Favorite", () =>
        {
            if (list.SelectedItem is not QuickAction item) return;
            var current = settings();
            var next = current.QuickPanelFavorites.ToList();
            if (!next.Remove(item.Label)) next.Add(item.Label);
            save(current with { QuickPanelFavorites = next });
            Update();
        });
        header.Children.Add(favorite);
        list.SelectionChanged += (_, _) =>
        {
            favorite.IsEnabled = list.SelectedItem is QuickAction;
            favorite.Content = list.SelectedItem is QuickAction item && settings().QuickPanelFavorites.Contains(item.Label)
                ? "Remove from Favorites" : "Pin as Favorite";
        };

        void Update()
        {
            var previous = list.SelectedItem as QuickAction;
            var query = search.Text.Trim();
            var matches = OrderFavorites(tools, settings().QuickPanelFavorites)
                .Where(item => Matches(item, QuickCategory.All, query)).Take(60).ToList();
            list.ItemsSource = matches;
            resultCount.Text = ResultCount(matches.Count);
            list.SelectedItem = previous is not null && matches.Contains(previous) ? previous : matches.FirstOrDefault();
        }

        search.TextChanged += (_, _) => Update();
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject element &&
                ItemsControl.ContainerFromElement(list, element) is ListBoxItem { Content: QuickAction action })
                Execute(window, action);
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (favorite.IsKeyboardFocused) return;
            if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); }
            else if (e.Key == Key.Enter && list.SelectedItem is QuickAction action) Execute(window, action);
            else if (e.Key is Key.Up or Key.Down && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.Items.Count - 1);
                list.ScrollIntoView(list.SelectedItem);
            }
            else return;
            e.Handled = true;
        };
        window.Loaded += (_, _) => search.Focus();
        Update();
        return root;
    }

    private void ConfigureCommand(Window window, CommandBarView view, IntPtr target)
    {
        var search = view.Search;
        var list = view.Results;
        var baseTools = AvailableTools().ToList();
        var localItems = Array.Empty<QuickAction>();
        var indexedItems = Array.Empty<QuickAction>();
        var lastQuery = string.Empty;
        var lastCategory = QuickCategory.All;

        void Update()
        {
            var query = search.Text.Trim();
            var category = view.Category;
            var matches = new List<QuickAction>();
            if (query.Length > 0)
            {
                if (category is QuickCategory.All or QuickCategory.Calculations && CommandMath.Solve(query) is { } result)
                    matches.Add(new(result, () => Clipboard.SetText(result), Category: QuickCategory.Calculations));
                if (category is QuickCategory.All or QuickCategory.Clipboard)
                    matches.AddRange((history()?.Matches(query) ?? []).Take(8)
                        .Select(item => new QuickAction("Clipboard · " + item.Preview, () => ClipboardVault.Copy(item), Category: QuickCategory.Clipboard)));
            }

            IEnumerable<QuickAction> sources = baseTools;
            if (query.Length > 0 || category is QuickCategory.Apps or QuickCategory.Files)
                sources = sources.Concat(localItems);
            if (indexedItems.Length > 0)
            {
                var existing = localItems.Where(item => item.Category == QuickCategory.Files)
                    .Select(item => item.Search).ToHashSet(StringComparer.OrdinalIgnoreCase);
                sources = sources.Concat(indexedItems.Where(item => !existing.Contains(item.Search)));
            }
            var filtered = sources.Where(item => Matches(item, category, query));
            if (query.Length > 0)
                filtered = filtered.OrderBy(item => MatchRank(item, query));
            matches.AddRange(filtered.Take(60));
            var selected = list.SelectedItem as QuickAction;
            list.ItemsSource = matches;
            var keep = lastQuery == query && lastCategory == category && selected is not null
                ? matches.FindIndex(item => item.Category == selected.Category && item.Label == selected.Label && item.Search == selected.Search)
                : -1;
            list.SelectedIndex = keep >= 0 ? keep : matches.Count == 0 ? -1 : 0;
            if (keep < 0 && list.SelectedItem is { } first) list.ScrollIntoView(first);
            lastQuery = query;
            lastCategory = category;
            view.ShowCount(matches.Count);
        }

        var process = WindowService.ProcessId(target);
        if (process != 0)
            window.Loaded += async (_, _) =>
            {
                try
                {
                    var commands = await Task.Run(() => WindowMenuCommands.Read(target, process));
                    if (window.IsVisible)
                    {
                        baseTools.AddRange(commands.Select(item => new QuickAction("Menu · " + item.Name,
                            () => RunMenuCommand(target, process, item), item.Shortcut, QuickCategory.Menus)));
                        Update();
                    }
                }
                catch (Exception error) { SettingsStore.Log(error); }
            };
        var indexTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        var indexing = false;
        var revision = 0;
        void QueueIndex()
        {
            revision++;
            indexedItems = [];
            indexTimer.Stop();
            if (search.Text.Trim().Length is >= 2 and <= 128 &&
                view.Category is QuickCategory.All or QuickCategory.Files)
                indexTimer.Start();
        }
        indexTimer.Tick += async (_, _) =>
        {
            if (indexing)
                return;
            indexTimer.Stop();
            indexing = true;
            var requested = revision;
            var query = search.Text.Trim();
            try
            {
                var items = await Task.Run(() => IndexedFiles.Find(query).Select(path =>
                    new QuickAction((Directory.Exists(path) ? "Folder · " : "File · ") + Path.GetFileName(path),
                        () => UtilityUi.ShellOpen(path), path, QuickCategory.Files)).ToArray());
                if (window.IsVisible && requested == revision)
                {
                    indexedItems = items;
                    Update();
                }
            }
            catch (Exception error) { SettingsStore.Log(error); }
            finally { indexing = false; }
        };
        view.FilterChanged += QueueIndex;
        window.Closed += (_, _) =>
        {
            revision++;
            indexTimer.Stop();
        };
        baseTools.Insert(0, new("Manage Command Shortcuts", OpenCommandShortcuts));
        baseTools.InsertRange(0, settings().CommandShortcuts.Select(item => new QuickAction(item.Name, item.Open, item.Target, QuickCategory.Shortcuts)));
        baseTools.AddRange(WindowService.Enumerate().Select(item => new QuickAction("Window · " + item.Title,
            () => { if (WindowService.ProcessId(item.Handle) == item.ProcessId) WindowService.Activate(item.Handle); }, Category: QuickCategory.Windows)));
        baseTools.AddRange(settings().TextSnippets.Select(snippet => new QuickAction("Snippet · " + snippet.Trigger,
            () => Clipboard.SetText(SnippetText.Expand(snippet.Text, DateTime.Now, Clipboard.GetText)), snippet.Text, QuickCategory.Snippets)));
        baseTools.AddRange(Emoji.Select(item => new QuickAction(item.Symbol + "  " + item.Name, () => Clipboard.SetText(item.Symbol), "emoji", QuickCategory.Emoji)));
        window.Loaded += async (_, _) =>
        {
            localItems = await Task.Run(LocalIndex);
            if (window.IsVisible)
                Update();
        };
        view.FilterChanged += Update;
        view.Chosen += item => Execute(window, item);
        Update();
    }

    private static int MatchRank(QuickAction item, string query)
    {
        var separator = item.Label.IndexOf(" · ", StringComparison.Ordinal);
        var title = separator < 0 ? item.Label : item.Label[(separator + 3)..];
        if (string.Equals(title, query, StringComparison.CurrentCultureIgnoreCase)) return 0;
        if (title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) return 1;
        return title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 2 : 3;
    }

    private static async void RunMenuCommand(IntPtr target, uint process, WindowMenuCommand item)
    {
        try
        {
            if (!WindowService.IsApplicationWindow(target) || WindowService.ProcessId(target) != process)
                throw new InvalidOperationException("The app window is no longer available.");
            await Task.Run(item.Run);
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            MessageBox.Show("The app could not run this menu command.", Program.AppName);
        }
    }

    internal static bool Matches(QuickAction item, QuickCategory category, string query) =>
        (category == QuickCategory.All || item.Category == category) &&
        (item.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
         item.Search.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    internal static string ResultCount(int count) => count switch
    {
        0 => "No matching results",
        1 => "1 result",
        _ => $"{count} results"
    };

    internal static IEnumerable<QuickAction> OrderFavorites(IEnumerable<QuickAction> tools, List<string> favorites) =>
        tools.OrderBy(tool => favorites.IndexOf(tool.Label) is var index && index >= 0 ? index : int.MaxValue);

    private void OpenCommandShortcuts() => UtilityUi.Show(shortcutEditor, "Command Shortcuts", 530, 310,
        _ => CommandShortcuts.Build(settings, save), window => shortcutEditor = window);

    private static void Execute(Window window, QuickAction action)
    {
        try
        {
            window.Close();
            action.Run();
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            MessageBox.Show(error.Message, Program.AppName);
        }
    }

    private static QuickAction[] LocalIndex()
    {
        var items = new List<QuickAction>();
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            var path = Environment.GetFolderPath(folder);
            try
            {
                foreach (var item in Directory.EnumerateFiles(path, "*.lnk", new EnumerationOptions
                    { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6,
                      AttributesToSkip = FileAttributes.ReparsePoint }).Take(500))
                    items.Add(new("App · " + Path.GetFileNameWithoutExtension(item), () => UtilityUi.ShellOpen(item), item, QuickCategory.Apps));
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { }
        }
        items.AddRange(PackagedApps.Find());
        foreach (var path in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), IslandDownloads.Folder() }
            .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos("*",
                    new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Take(250))
                    items.Add(new((item is DirectoryInfo ? "Folder · " : "File · ") + item.Name,
                        () => UtilityUi.ShellOpen(item.FullName), item.FullName, QuickCategory.Files));
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { }
        }
        return items.ToArray();
    }

    private static readonly (string Symbol, string Name)[] Emoji =
    [
        ("😀","Smile"),("😂","Laugh"),("❤️","Heart"),("👍","Thumbs Up"),("✅","Check"),("✨","Sparkles"),
        ("🎉","Party"),("🔥","Fire"),("💡","Idea"),("👀","Eyes"),("🙏","Thanks"),("🚀","Rocket")
    ];
}
