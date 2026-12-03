using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Dako;

internal sealed record ScratchNote(Guid Id, string Title, string Body);

internal sealed class ScratchpadFeature(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save) : IFeature
{
    internal const string Id = "scratchpad";
    private const int NoteLimit = 200_000;
    private Window? overlay;
    private IDisposable? shortcut;
    private bool stopping;

    public void Start() => shortcut = hotkeys.Register("scratchpad.open", "Open Scratchpad", 3, 0x4E, Open);
    public void Dispose()
    {
        stopping = true;
        try { overlay?.Close(); }
        finally { stopping = false; }
        shortcut?.Dispose();
        shortcut = null;
    }
    internal void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeatureScratchpad"), 760, 500, Build, window => overlay = window);

    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("IslandOpenScratchpad"), Open);

    private FrameworkElement Build(Window window)
    {
        var baseline = read().ScratchNotes.ToList();
        var notes = baseline.ToList();
        if (notes.Count == 0)
            notes.Add(new(Guid.NewGuid(), "Untitled", ""));
        var active = notes[0];
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        var dirty = false;
        var root = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        var actions = new WrapPanel();
        header.Children.Add(actions);
        var picker = new ComboBox { DisplayMemberPath = nameof(ScratchNote.Title), Margin = new Thickness(0, 4, 0, 4) };
        var search = new TextBox { ToolTip = "Search note titles and text", Margin = new Thickness(0, 4, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search note titles and text");
        var title = new TextBox { MaxLength = 100, Margin = new Thickness(0, 0, 0, 5) };
        System.Windows.Automation.AutomationProperties.SetName(title, "Note title");
        header.Children.Add(search);
        header.Children.Add(picker);
        header.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityScratchpadNoteTitle")));
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var body = new Grid();
        var editorColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var previewColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        body.ColumnDefinitions.Add(editorColumn);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(previewColumn);
        var text = new TextBox { AcceptsReturn = true, AcceptsTab = true, MaxLength = NoteLimit, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 6, 0) };
        System.Windows.Automation.AutomationProperties.SetName(text, "Note text");
        var preview = new FlowDocumentScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 34, 37)),
            Foreground = Dako.ThemeInk.Primary, Margin = new Thickness(6, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(preview, "Markdown preview");
        var splitter = new GridSplitter { Width = 5, Background = System.Windows.Media.Brushes.DimGray,
            HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns };
        System.Windows.Automation.AutomationProperties.SetName(splitter, "Resize note and preview");
        Grid.SetColumn(splitter, 1);
        var stats = UtilityUi.Text(string.Empty);
        DockPanel.SetDock(stats, Dock.Bottom);
        root.Children.Add(stats);
        actions.Children.Add(SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityScratchpadMarkdownPreview"), true, visible =>
        {
            preview.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            splitter.Visibility = preview.Visibility;
            previewColumn.Width = visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        }));
        Grid.SetColumn(preview, 2);
        body.Children.Add(text);
        body.Children.Add(splitter);
        body.Children.Add(preview);
        root.Children.Add(body);

        bool selecting = false;
        void FilterNotes()
        {
            var wasSelecting = selecting;
            selecting = true;
            var choices = notes.Where(note => MatchesSearch(note, search.Text.Trim())).ToArray();
            picker.ItemsSource = choices;
            picker.SelectedItem = choices.FirstOrDefault(note => note.Id == active.Id);
            picker.ToolTip = choices.Length == 0 ? "No notes match this search." : $"{choices.Length} matching notes";
            selecting = wasSelecting;
        }
        search.TextChanged += (_, _) => FilterNotes();
        void LoadNote(ScratchNote note)
        {
            selecting = true;
            active = note;
            FilterNotes();
            title.Text = note.Title;
            text.Text = note.Body;
            preview.Document = Render(note.Body);
            UpdateStats();
            selecting = false;
        }
        bool SavePending()
        {
            timeout.Stop();
            if (!dirty)
                return true;
            var current = read();
            var updated = Merge(baseline, notes, current.ScratchNotes);
            save(current with { ScratchNotes = updated });
            dirty = !read().ScratchNotes.SequenceEqual(updated);
            if (!dirty)
            {
                baseline = updated;
                notes = updated.ToList();
                if (notes.Count == 0)
                    notes.Add(new(Guid.NewGuid(), "Untitled", ""));
                var savedActive = notes.FirstOrDefault(note => note.Id == active.Id) ?? notes[0];
                if (savedActive != active)
                    LoadNote(savedActive);
                else
                    FilterNotes();
            }
            UpdateStats();
            return !dirty;
        }
        void UpdateStats() => stats.Text = $"{CountWords(active.Body)} words · {active.Body.Length} characters"
            + (dirty ? " · Unsaved. Press Ctrl+S to retry." : "");
        void Schedule()
        {
            if (selecting)
                return;
            var index = notes.FindIndex(note => note.Id == active.Id);
            active = active with { Title = string.IsNullOrWhiteSpace(title.Text) ? "Untitled" : title.Text, Body = text.Text };
            notes[index] = active;
            dirty = true;
            timeout.Stop();
            timeout.Start();
        }
        timeout.Tick += (_, _) =>
        {
            preview.Document = Render(text.Text);
            FilterNotes();
            SavePending();
        };
        window.Closing += (_, args) =>
        {
            if (!SavePending() && !stopping)
                args.Cancel = true;
        };
        title.TextChanged += (_, _) => Schedule();
        text.TextChanged += (_, _) => Schedule();
        window.PreviewKeyDown += (_, keys) =>
        {
            if (keys.Key != System.Windows.Input.Key.S || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control)
                return;
            SavePending();
            preview.Document = Render(text.Text);
            FilterNotes();
            keys.Handled = true;
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (!selecting && picker.SelectedItem is ScratchNote note)
                LoadNote(notes.First(item => item.Id == note.Id));
        };
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScratchpadNewNote"), () =>
        {
            search.Clear();
            var next = new ScratchNote(Guid.NewGuid(), "Untitled", "");
            notes.Add(next);
            LoadNote(next);
            dirty = true;
            SavePending();
        }));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScratchpadDuplicateNote"), () =>
        {
            AddCopy(Duplicate(active));
        }));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScratchpadDeleteNote"), async () =>
        {
            var selectedNote = active;
            if (!await DakoDialogs.Confirm(window, string.Format(ShellStrings.Text("DialogDeleteNote"), selectedNote.Title), ShellStrings.Text("FeatureScratchpad")))
                return;
            notes.RemoveAll(note => note.Id == selectedNote.Id);
            if (notes.Count == 0)
                notes.Add(new(Guid.NewGuid(), "Untitled", ""));
            search.Clear();
            LoadNote(notes[0]);
            dirty = true;
            SavePending();
        }));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScratchpadExportMarkdown"), () =>
        {
            var invalid = Path.GetInvalidFileNameChars();
            var filename = string.Concat(active.Title.Select(character => invalid.Contains(character) ? '-' : character));
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = filename, Filter = "Markdown (*.md)|*.md" };
            if (dialog.ShowDialog(window) == true)
                File.WriteAllText(dialog.FileName, active.Body);
        }));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScratchpadImportText"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Markdown or plain text|*.md;*.markdown;*.txt" };
            if (dialog.ShowDialog(window) != true)
                return;
            AddCopy(ReadNote(dialog.FileName));
        }));
        void AddCopy(ScratchNote note)
        {
            search.Clear();
            notes.Add(note);
            LoadNote(note);
            dirty = true;
            SavePending();
        }
        LoadNote(active);
        return root;
    }

    internal static List<ScratchNote> Merge(IReadOnlyList<ScratchNote> baseline, IReadOnlyList<ScratchNote> draft,
        IReadOnlyList<ScratchNote> latest)
    {
        var before = baseline.GroupBy(note => note.Id).ToDictionary(group => group.Key, group => group.First());
        var edited = draft.GroupBy(note => note.Id).ToDictionary(group => group.Key, group => group.First());
        var result = new List<ScratchNote>();
        var kept = new HashSet<Guid>();
        foreach (var note in latest)
        {
            if (before.ContainsKey(note.Id) && !edited.ContainsKey(note.Id))
                continue;
            result.Add(edited.TryGetValue(note.Id, out var changed) && before.GetValueOrDefault(note.Id) != changed
                ? changed : note);
            kept.Add(note.Id);
        }
        foreach (var note in draft)
            if (!kept.Contains(note.Id) && before.GetValueOrDefault(note.Id) != note)
                result.Add(note);
        return result;
    }

    internal static int CountWords(string text)
    {
        var count = 0;
        var inWord = false;
        foreach (var character in text)
        {
            var word = !char.IsWhiteSpace(character);
            if (word && !inWord)
                count++;
            inWord = word;
        }
        return count;
    }

    internal static ScratchNote Duplicate(ScratchNote note)
    {
        const string suffix = " (Copy)";
        return new(Guid.NewGuid(), note.Title[..Math.Min(100 - suffix.Length, note.Title.Length)] + suffix, note.Body);
    }

    internal static ScratchNote ReadNote(string path)
    {
        using var reader = File.OpenText(path);
        var buffer = new char[NoteLimit + 1];
        var count = reader.ReadBlock(buffer, 0, buffer.Length);
        if (count > NoteLimit)
            throw new InvalidDataException("Notes can contain up to 200,000 characters.");
        var name = Path.GetFileNameWithoutExtension(path).Trim();
        return new(Guid.NewGuid(), name.Length == 0 ? "Untitled" : name[..Math.Min(name.Length, 100)], new string(buffer, 0, count));
    }

    internal static bool MatchesSearch(ScratchNote note, string query) => note.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || note.Body.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private static FlowDocument Render(string markdown)
    {
        var document = new FlowDocument { PagePadding = new Thickness(10) };
        foreach (var block in Markdown.Parse(markdown))
        {
            if (block is LeafBlock leaf && leaf.Inline is not null)
            {
                var paragraph = new Paragraph();
                foreach (var inline in leaf.Inline)
                    AddInline(paragraph.Inlines, inline);
                if (block is HeadingBlock heading)
                {
                    paragraph.FontSize = Math.Max(15, 26 - heading.Level * 2);
                    paragraph.FontWeight = FontWeights.SemiBold;
                }
                document.Blocks.Add(paragraph);
            }
            else if (block is CodeBlock code)
                document.Blocks.Add(new Paragraph(new Run(code.Lines.ToString())) { FontFamily = new("Consolas") });
            else if (block is Markdig.Syntax.ListBlock list)
            {
                foreach (var item in list.OfType<ListItemBlock>())
                {
                    var paragraph = new Paragraph(new Run("• "));
                    foreach (var rich in item.OfType<LeafBlock>())
                        if (rich.Inline is not null)
                            foreach (var inline in rich.Inline)
                                AddInline(paragraph.Inlines, inline);
                    document.Blocks.Add(paragraph);
                }
            }
        }
        return document;
    }

    private static void AddInline(InlineCollection target, Markdig.Syntax.Inlines.Inline source)
    {
        switch (source)
        {
            case LiteralInline literal: target.Add(new Run(literal.Content.ToString())); break;
            case CodeInline code: target.Add(new Run(code.Content) { FontFamily = new("Consolas") }); break;
            case LineBreakInline: target.Add(new LineBreak()); break;
            case ContainerInline container:
                Span span = source is EmphasisInline emphasis
                    ? emphasis.DelimiterCount >= 2 ? new Bold() : new Italic()
                    : new Span();
                foreach (var child in container)
                    AddInline(span.Inlines, child);
                target.Add(span);
                break;
        }
    }
}
