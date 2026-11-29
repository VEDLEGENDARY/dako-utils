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
internal sealed record QuickAction(string Label, Action Run, string Search = "", QuickCategory Category = QuickCategory.Tools)
{
    public string Title => Label.IndexOf(" · ", StringComparison.Ordinal) is var separator && separator >= 0
        ? Label[(separator + 3)..] : Label;

    public string Detail => Category is QuickCategory.Apps or QuickCategory.Files or QuickCategory.Shortcuts
        ? Search : Kind;

    public string Kind => Category switch
    {
        QuickCategory.Apps => "App",
        QuickCategory.Files => Label.StartsWith("Folder · ", StringComparison.Ordinal) ? "Folder" : "File",
        QuickCategory.Clipboard => "Clipboard",
        QuickCategory.Shortcuts => "Shortcut",
        QuickCategory.Windows => "Window",
        QuickCategory.Menus => "Menu action",
        QuickCategory.Calculations => "Calculation",
        QuickCategory.Snippets => "Snippet",
        QuickCategory.Emoji => "Emoji",
        _ => "Tool"
    };
}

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

        var command = surface == QuickSurface.Command;
        var cursor = Forms.Cursor.Position;
        var target = WindowService.Foreground;
        if (command && !WindowService.IsApplicationWindow(target))
            target = previousWindow?.Invoke() ?? IntPtr.Zero;
        if (command)
        {
            var picker = OverlayHost.Create(Title(surface), true, 560, 50);
            var view = new CommandBarView(settings().CommandBarCompact);
            ConfigureCommand(picker, view, target);
            overlay = picker;
            picker.Closed += (_, _) => overlay = null;
            view.Present(picker, cursor, target);
            return;
        }
        var window = surface == QuickSurface.Radial
            ? QuickRadialView.Create(Title(surface), cursor, settings(), AvailableTools(), Execute)
            : QuickPanelView.Create(Title(surface), cursor, settings, save, history, AvailableTools(), Execute);
        overlay = window;
        window.Closed += (_, _) => overlay = null;
        window.Show();
        window.Activate();
    }

    private IReadOnlyList<QuickAction> AvailableTools() =>
        tools().Where(tool => tool.Label != Title(surface)).Concat([
            new("Toggle Dark Appearance", QuickToggles.ToggleTheme),
            new("Show or Hide Desktop Icons", QuickToggles.ToggleDesktopIcons),
            new("Lock Screen", QuickToggles.Lock),
            new("Empty Recycle Bin", QuickToggles.EmptyRecycleBin),
            new("Open File Explorer", () => UtilityUi.ShellOpen("explorer.exe")),
        ]).ToArray();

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
        var indexTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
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
