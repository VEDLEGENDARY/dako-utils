using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako;

internal enum QuickSurface { Command, Panel, Radial }

internal enum QuickCategory { All, Tools, Apps, Windows, Files, Clipboard, Snippets, Emoji, Shortcuts, Calculations, Menus }
internal sealed record QuickAction(string Label, Action Run, string Search = "", QuickCategory Category = QuickCategory.Tools)
{
    private readonly string plainTitle = Label.IndexOf(" · ", StringComparison.Ordinal) is var separator && separator >= 0
        ? Label[(separator + 3)..] : Label;
    internal string? LocalizedTitle { get; init; }
    public string Title => LocalizedTitle ?? plainTitle;
    internal string RankTitle => Category == QuickCategory.Emoji && Title.IndexOf("  ", StringComparison.Ordinal) is >= 0 and var prefix
        ? Title[(prefix + 2)..] : Title;

    public string Detail => Category is QuickCategory.Apps or QuickCategory.Files or QuickCategory.Shortcuts
        ? Search : Kind;

    public string Kind { get; } = Text(Category switch
    {
        QuickCategory.Apps => "CommandKindApp",
        QuickCategory.Files => Label.StartsWith("Folder · ", StringComparison.Ordinal) ? "CommandKindFolder" : "CommandKindFile",
        QuickCategory.Clipboard => "CommandCategoryClipboard",
        QuickCategory.Shortcuts => "CommandKindShortcut",
        QuickCategory.Windows => "TopBarWindow",
        QuickCategory.Menus => "CommandKindMenu",
        QuickCategory.Calculations => "CommandKindCalculation",
        QuickCategory.Snippets => "CommandKindSnippet",
        QuickCategory.Emoji => "CommandCategoryEmoji",
        _ => "CommandKindTool"
    });
}

internal sealed class QuickToolsFeature(QuickSurface surface, HotkeyService hotkeys, Func<AppSettings> settings, Action<AppSettings> save,
    Func<ClipboardFeature?> history, Func<IReadOnlyList<QuickAction>> tools, Func<IntPtr>? previousWindow = null, Action? commandOpened = null, Func<Rect?>? summonOrigin = null) : IFeature
{
    internal static string Id(QuickSurface surface) => surface switch
    {
        QuickSurface.Command => "command-bar",
        QuickSurface.Panel => "quick-panel",
        _ => "radial-menu"
    };

    internal static string Title(QuickSurface surface) => ShellStrings.Text(surface switch
    {
        QuickSurface.Command => "FirstRunCommand",
        QuickSurface.Panel => "FeatureQuickPanel",
        _ => "FeatureRadial"
    });

    private Window? overlay;
    internal (double ConstructMs, double ConfigureMs, double PresentMs) CommandOpenTimings { get; private set; }
    internal (double ShowMs, double LoadedMs, double ContentRenderedMs, double ActivateMs) CommandPresentation { get; private set; }
    private Window? shortcutEditor;
    private Window? radialEditor;
    private CommandIndex? commandIndex;
    private DispatcherOperation? primeCommand;
    private (CommandBarView View, bool Compact)? primedCommand;
    private readonly Dictionary<string, string> querySelections = new(StringComparer.CurrentCultureIgnoreCase);

    public void Start(FeatureContext context)
    {
        var key = surface == QuickSurface.Command ? 0x42u : surface == QuickSurface.Panel ? 0x56u : 0x52u;
        context.Own(hotkeys.Register(Id(surface) + ".open", string.Format(Text("CommandOpenSurface"), Title(surface)), 3, key, Open));
        if (surface == QuickSurface.Command)
            primeCommand = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
            {
                bool compact = settings().CommandBarCompact;
                var view = new CommandBarView(compact);
                view.ShowCount(0);
                view.Measure(new Size(560, double.PositiveInfinity));
                primedCommand = (view, compact);
            }, DispatcherPriority.ApplicationIdle);
    }

    public void Dispose()
    {
        primeCommand?.Abort();
        primedCommand = null;
        overlay?.Close();
        shortcutEditor?.Close();
        radialEditor?.Close();
        commandIndex?.Dispose();
        commandIndex = null;
    }
    public FrameworkElement SettingsView
    {
        get
        {
            var open = SettingsSchema.Action(string.Format(Text("CommandOpenSurface"), Title(surface)), Open);
            return surface switch
            {
                QuickSurface.Command => SettingsSchema.Rows(open,
                    SettingsSchema.Toggle(Text("CommandCompactSetting"), settings().CommandBarCompact,
                        value => save(settings() with { CommandBarCompact = value }))),
                QuickSurface.Radial => SettingsSchema.Rows(open,
                    SettingsSchema.Action(Text("UtilityQuickToolsManageRadialProfiles"), () =>
                        UtilityUi.Show(radialEditor, Text("UtilityQuickToolsRadialProfiles"), 480, 355,
                            _ => RadialProfiles.Build(settings, save, AvailableTools()), value => radialEditor = value))),
                _ => SettingsSchema.Rows(open)
            };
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
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var picker = OverlayHost.Create(Title(surface), true, 560, 50);
            primeCommand?.Abort();
            primeCommand = null;
            bool compact = settings().CommandBarCompact;
            var view = primedCommand is { } primed && primed.Compact == compact ? primed.View : new CommandBarView(compact);
            primedCommand = null;
            var constructed = System.Diagnostics.Stopwatch.GetTimestamp();
            ConfigureCommand(picker, view, target);
            var configured = System.Diagnostics.Stopwatch.GetTimestamp();
            overlay = picker;
            picker.Closed += (_, _) => overlay = null;
            CommandPresentation = (double.NaN, double.NaN, double.NaN, double.NaN);
            picker.Loaded += (_, _) => CommandPresentation = CommandPresentation with
            { LoadedMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds };
            picker.ContentRendered += (_, _) => CommandPresentation = CommandPresentation with
            { ContentRenderedMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds };
            var (show, activate) = view.Present(picker, cursor, target, summonOrigin?.Invoke());
            CommandPresentation = CommandPresentation with { ShowMs = show, ActivateMs = activate };
            CommandOpenTimings = (System.Diagnostics.Stopwatch.GetElapsedTime(start, constructed).TotalMilliseconds,
                System.Diagnostics.Stopwatch.GetElapsedTime(constructed, configured).TotalMilliseconds,
                System.Diagnostics.Stopwatch.GetElapsedTime(configured).TotalMilliseconds);
            commandOpened?.Invoke();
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
            new("Toggle Dark Appearance", QuickToggles.ToggleTheme) { LocalizedTitle = Text("CommandToggleTheme") },
            new("Show or Hide Desktop Icons", QuickToggles.ToggleDesktopIcons) { LocalizedTitle = Text("CommandToggleDesktop") },
            new("Lock Screen", QuickToggles.Lock) { LocalizedTitle = Text("CommandLock") },
            new("Empty Recycle Bin", QuickToggles.EmptyRecycleBin) { LocalizedTitle = Text("CommandEmptyRecycleBin") },
            new("Open File Explorer", () => UtilityUi.ShellOpen("explorer.exe")) { LocalizedTitle = Text("TopBarOpenFiles") },
        ]).ToArray();

    private void ConfigureCommand(Window window, CommandBarView view, IntPtr target)
    {
        var search = view.Search;
        var list = view.Results;
        var rows = new ObservableCollection<QuickAction>();
        List<QuickAction>? baseTools = null;
        var localItems = Array.Empty<QuickAction>();
        var indexedItems = Array.Empty<QuickAction>();
        var lastQuery = string.Empty;
        var lastCategory = QuickCategory.All;

        void Update()
        {
            if (list.ItemsSource is null)
            {
                var grouped = new ListCollectionView(rows);
                grouped.GroupDescriptions.Add(new PropertyGroupDescription(nameof(QuickAction.Kind)));
                list.ItemsSource = grouped;
            }
            var query = search.Text.Trim();
            var category = view.Category;
            var matches = new List<QuickAction>();
            if (query.Length > 0)
            {
                if (category is QuickCategory.All or QuickCategory.Calculations && CommandMath.Solve(query) is { } result)
                    matches.Add(new(result, () => Clipboard.SetText(result), Category: QuickCategory.Calculations));
                if (category is QuickCategory.All or QuickCategory.Clipboard)
                    if (history() is { } clips)
                        matches.AddRange(clips.Matches(query).Take(8).Select(item =>
                            new QuickAction("Clipboard · " + item.Preview, async () =>
                            {
                                try { await clips.CopyAsync(item); }
                                catch (Exception error) { DakoDialogs.Show(error.Message, Program.AppName); }
                            }, Category: QuickCategory.Clipboard)));
            }

            IEnumerable<QuickAction> sources = Tools();
            if (query.Length > 0 || category is QuickCategory.Apps or QuickCategory.Files)
                sources = sources.Concat(localItems);
            if (category == QuickCategory.Emoji || category == QuickCategory.All && query.Length > 0)
                sources = sources.Concat(EmojiCatalog.Actions);
            if (indexedItems.Length > 0)
            {
                var existing = localItems.Where(item => item.Category == QuickCategory.Files)
                    .Select(item => item.Search).ToHashSet(StringComparer.OrdinalIgnoreCase);
                sources = sources.Concat(indexedItems.Where(item => !existing.Contains(item.Search)));
            }
            var filtered = sources.Where(item => Matches(item, category, query));
            if (query.Length == 0)
                matches.AddRange(filtered.Take(60));
            else
            {
                querySelections.TryGetValue(query, out var preferred);
                var ranked = filtered.Select((item, index) => (Item: item,
                    Rank: string.Equals(item.Label, preferred, StringComparison.Ordinal) ? -1 : MatchRank(item, query), Index: index));
                var order = Comparer<(QuickAction Item, int Rank, int Index)>.Create((a, b) =>
                    a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Index.CompareTo(b.Index));
                matches.AddRange(TopResults.Select(ranked, 60, order).Select(result => result.Item));
            }
            var selected = list.SelectedItem as QuickAction;
            var retained = matches.ToHashSet();
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (retained.Contains(rows[i])) continue;
                view.AnimateRowExit(rows[i]);
                rows.RemoveAt(i);
            }
            for (int i = 0; i < matches.Count; i++)
            {
                var entry = matches[i];
                if (i < rows.Count && rows[i] == entry) continue;
                int old = rows.IndexOf(entry);
                if (old >= 0) rows.Move(old, i);
                else { rows.Insert(i, entry); view.QueueRowEntrance(entry); }
            }
            var keep = lastQuery == query && lastCategory == category && selected is not null
                ? matches.FindIndex(item => item.Category == selected.Category && item.Label == selected.Label && item.Search == selected.Search)
                : -1;
            if (keep >= 0) list.SelectedItem = matches[keep];
            else list.SelectedIndex = matches.Count == 0 ? -1 : 0;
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
                        Tools().AddRange(commands.Select(item => new QuickAction("Menu · " + item.Name,
                            () => RunMenuCommand(target, process, item), item.Shortcut, QuickCategory.Menus)));
                        Update();
                    }
                }
                catch (Exception error) { SettingsStore.Log(error); }
            };
        IDisposable? indexJob = null;
        CancellationTokenSource? indexSearch = null;
        bool indexRequested = false;
        var revision = 0;
        void QueueIndex()
        {
            revision++;
            indexedItems = [];
            indexSearch?.Cancel();
            indexJob?.Dispose();
            indexJob = null;
            indexRequested = false;
            if (search.Text.Trim().Length is < 2 or > 128 ||
                view.Category is not (QuickCategory.All or QuickCategory.Files))
                return;
            indexJob = UiScheduler.Current.After(window.Dispatcher, TimeSpan.FromMilliseconds(60), () =>
            {
                indexJob = null;
                indexRequested = true;
                _ = ReadIndexAsync();
            });
        }

        async Task ReadIndexAsync()
        {
            if (!indexRequested || indexSearch is not null || !window.IsVisible)
                return;

            indexRequested = false;
            using var cancellation = new CancellationTokenSource();
            indexSearch = cancellation;
            var requested = revision;
            var query = search.Text.Trim();
            var token = cancellation.Token;
            try
            {
                var items = await Task.Run(() => IndexedFiles.Find(query, token).Select(path =>
                {
                    token.ThrowIfCancellationRequested();
                    return new QuickAction((Directory.Exists(path) ? "Folder · " : "File · ") + Path.GetFileName(path),
                        () => UtilityUi.ShellOpen(path), path, QuickCategory.Files);
                }).ToArray(), token);
                if (!token.IsCancellationRequested && window.IsVisible && requested == revision)
                {
                    indexedItems = items;
                    Update();
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { SettingsStore.Log(error); }
            finally
            {
                indexSearch = null;
                if (indexRequested)
                    _ = ReadIndexAsync();
            }
        }
        view.FilterChanged += QueueIndex;
        window.Closed += (_, _) =>
        {
            revision++;
            indexRequested = false;
            indexJob?.Dispose();
            indexJob = null;
            indexSearch?.Cancel();
            view.FilterChanged -= QueueIndex;
        };
        window.Loaded += (_, _) =>
        {
            _ = window.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var windows = await Task.Run(WindowService.Enumerate);
                    if (!window.IsVisible) return;
                    Tools().AddRange(windows.Select(item => new QuickAction("Window · " + item.Title,
                        () => { if (WindowService.ProcessId(item.Handle) == item.ProcessId) WindowService.Activate(item.Handle); },
                        Category: QuickCategory.Windows)));
                    Update();
                }
                catch (Exception error) { SettingsStore.Log(error); }
            }, DispatcherPriority.Background);
        };
        CommandIndex? mountedIndex = null;
        int refreshQueued = 0;
        int localRequest = 0;
        void QueueLocalRefresh()
        {
            if (Interlocked.Exchange(ref refreshQueued, 1) != 0)
                return;
            _ = window.Dispatcher.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref refreshQueued, 0);
                _ = RefreshLocalAsync();
            }, DispatcherPriority.Background);
        }
        async Task RefreshLocalAsync()
        {
            if (mountedIndex is not { } index || !window.IsVisible)
                return;
            int requested = ++localRequest;
            try
            {
                var found = await index.ReadAsync();
                if (mountedIndex == index && requested == localRequest && window.IsVisible)
                {
                    localItems = found;
                    Update();
                }
            }
            catch (Exception error) { SettingsStore.Log(error); }
        }
        window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
        {
            if (!window.IsVisible) return;
            mountedIndex = commandIndex ??= new CommandIndex();
            mountedIndex.PackageCatalogChanged += QueueLocalRefresh;
            _ = RefreshLocalAsync();
        }, DispatcherPriority.Background);
        window.Closed += (_, _) =>
        {
            if (mountedIndex is not null)
                mountedIndex.PackageCatalogChanged -= QueueLocalRefresh;
            mountedIndex = null;
        };
        view.FilterChanged += Update;
        view.Chosen += item =>
        {
            string chosenQuery = search.Text.Trim();
            if (chosenQuery.Length > 0)
            {
                if (querySelections.Count >= 128 && !querySelections.ContainsKey(chosenQuery))
                    querySelections.Remove(querySelections.Keys.First());
                querySelections[chosenQuery] = item.Label;
            }
            Execute(window, item);
        };
        view.ShowCount(0);

        List<QuickAction> Tools()
        {
            if (baseTools is not null) return baseTools;
            var current = settings();
            var entries = current.CommandShortcuts
                .Select(item => new QuickAction(item.Name, item.Open, item.Target, QuickCategory.Shortcuts)).ToList();
            entries.Add(new("Manage Command Shortcuts", OpenCommandShortcuts) { LocalizedTitle = Text("CommandManageShortcuts") });
            entries.AddRange(AvailableTools());
            entries.AddRange(current.TextSnippets.Select(snippet => new QuickAction("Snippet · " + snippet.Trigger,
                () => Clipboard.SetText(SnippetText.Expand(snippet.Text, DateTime.Now, Clipboard.GetText)), snippet.Text, QuickCategory.Snippets)));
            return baseTools = entries;
        }
        window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
        {
            if (window.IsVisible) Update();
        }, DispatcherPriority.Background);
    }

    private static int MatchRank(QuickAction item, string query)
    {
        var title = item.RankTitle;
        if (string.Equals(title, query, StringComparison.CurrentCultureIgnoreCase)) return 0;
        if (title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) return 1;
        return title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 2 : 3;
    }

    private static async void RunMenuCommand(IntPtr target, uint process, WindowMenuCommand item)
    {
        try
        {
            if (!WindowService.IsApplicationWindow(target) || WindowService.ProcessId(target) != process)
                throw new InvalidOperationException(Text("CommandWindowGone"));
            await Task.Run(item.Run);
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(ShellStrings.Text("DialogMenuFailed"), Program.AppName);
        }
    }

    internal static bool Matches(QuickAction item, QuickCategory category, string query) =>
        (category == QuickCategory.All || item.Category == category) &&
        (item.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
         item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
         item.Kind.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
         item.Search.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    internal static string ResultCount(int count) => count switch
    {
        0 => Text("CommandNoResults"),
        1 => Text("CommandOneResult"),
        _ => string.Format(Text("CommandResultsCount"), count)
    };

    internal static IEnumerable<QuickAction> OrderFavorites(IEnumerable<QuickAction> tools, List<string> favorites) =>
        tools.OrderBy(tool => favorites.IndexOf(tool.Label) is var index && index >= 0 ? index : int.MaxValue);

    private void OpenCommandShortcuts() => UtilityUi.Show(shortcutEditor, Dako.ShellStrings.Text("UtilityQuickToolsCommandShortcuts"), 530, 310,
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
            DakoDialogs.Show(error.Message, Program.AppName);
        }
    }

}
