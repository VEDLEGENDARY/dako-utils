using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dako;

internal sealed class SnippetsFeature(InputHookService hooks, HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save,
    Func<IntPtr> panelTarget) : IFeature
{
    internal const string Id = "text-snippets";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private IDisposable? shortcut;
    private IDisposable? subscription;
    private WindowEvents? foreground;
    private Window? picker;
    private IntPtr pickerTarget;
    private bool running;
    private bool collectTrigger;
    private bool swallowTab;
    private IntPtr typingWindow;
    private string prefix = string.Empty;
    private long lastCharacter;
    private TypingContext? context;

    public void Start()
    {
        running = true;
        try { shortcut = hotkeys.Register("snippets.open", "Open Snippet Menu", 3, 0x4B, () => OpenPicker(WindowService.Foreground)); }
        catch (Win32Exception error) { SettingsStore.Log(error); }
        SettingsChanged();
    }

    public void SettingsChanged()
    {
        var settings = read();
        if (settings.SnippetApps.Count == 0 || settings.TextSnippets.Count == 0)
        {
            StopInline();
            return;
        }
        SetTypingContext(WindowService.Foreground);
        if (subscription is not null)
            return;
        foreground = new(3, 3, (_, window) => SetTypingContext(window));
        subscription = hooks.Subscribe(HandleKey, ResetOnClick);
    }

    private void SetTypingContext(IntPtr window)
    {
        TypingContext? next = null;
        var settings = read();
        if (WindowService.IsApplicationWindow(window) && !WindowService.IsFullscreen(window) && UsesUsLayout(window) &&
            WindowAppInfo.Executable(WindowService.ProcessId(window)) is { } executable &&
            settings.SnippetApps.Contains(executable, StringComparer.OrdinalIgnoreCase))
        {
            next = new(window, settings.TextSnippets.ToDictionary(item => item.Trigger, StringComparer.OrdinalIgnoreCase));
        }
        Volatile.Write(ref context, next);
    }

    private bool ResetOnClick(InputHookService.InputEvent mouse)
    {
        if (collectTrigger && (mouse.Flags & 1) == 0 && mouse.Message is 0x201 or 0x204 or 0x207 or 0x20B)
            ClearTrigger();
        return false;
    }

    private bool HandleKey(InputHookService.InputEvent key)
    {
        if ((key.Flags & 0x10) != 0)
            return false;
        var released = (key.Flags & 0x80) != 0;
        if (key.Code == 0x09 && swallowTab)
        {
            if (released)
                swallowTab = false;
            return true;
        }
        if (released)
            return false;
        var target = Volatile.Read(ref context);
        if (target is null || WindowService.Foreground != target.Window)
        {
            ClearTrigger();
            return false;
        }
        var modifier = InputInjection.Held(0x10) || InputInjection.Held(0x11) || InputInjection.Held(0x12)
            || InputInjection.Held(0x5B) || InputInjection.Held(0x5C);
        var now = Environment.TickCount64;
        if (target.Window != typingWindow || modifier || now - lastCharacter > 3000)
            ClearTrigger();
        if (modifier)
            return false;

        if (key.Code == 0xBA)
        {
            if (!UsesUsLayout(target.Window))
            {
                ClearTrigger();
                return false;
            }
            collectTrigger = true;
            lastCharacter = now;
            typingWindow = target.Window;
            prefix = string.Empty;
        }
        else if (collectTrigger && key.Code is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A)
        {
            prefix += (char)key.Code;
            lastCharacter = now;
            if (prefix.Length > TextSnippet.MaxTriggerLength)
                ClearTrigger();
        }
        else if (collectTrigger && key.Code == 0x08 && prefix.Length > 0)
        {
            prefix = prefix[..^1];
            lastCharacter = now;
        }
        else if (collectTrigger && key.Code == 0x09 && target.Snippets.TryGetValue(prefix, out var snippet))
        {
            if (!UsesUsLayout(target.Window))
            {
                ClearTrigger();
                return false;
            }
            var erase = prefix.Length + 1;
            ClearTrigger();
            swallowTab = true;
            ui.BeginInvoke(() =>
            {
                if (ReferenceEquals(Volatile.Read(ref context), target) && UsesUsLayout(target.Window))
                    ApplySnippet(target.Window, snippet, erase);
            }, DispatcherPriority.Input);
            return true;
        }
        else
            ClearTrigger();
        return false;
    }

    private void ClearTrigger()
    {
        collectTrigger = false;
        typingWindow = IntPtr.Zero;
        prefix = string.Empty;
    }

    private void StopInline()
    {
        Volatile.Write(ref context, null);
        if (subscription is not null)
        {
            hooks.OnHookThread(() => { ClearTrigger(); swallowTab = false; });
            subscription.Dispose();
            subscription = null;
        }
        foreground?.Dispose();
        foreground = null;
    }

    private static bool UsesUsLayout(IntPtr window)
    {
        var thread = GetWindowThreadProcessId(window, out _);
        return (GetKeyboardLayout(thread).ToInt64() & 0xffff) == 0x0409;
    }

    private void ApplySnippet(IntPtr target, TextSnippet snippet, int erase)
    {
        if (!running || WindowService.Foreground != target || !WindowService.IsApplicationWindow(target))
            return;
        try
        {
            var text = SnippetText.Expand(snippet.Text, DateTime.Now, Clipboard.GetText);
            if (WindowService.Foreground == target)
                InputInjection.Text(text, erase);
        }
        catch (ExternalException error) { SettingsStore.Log(error); }
    }

    private void OpenPicker(IntPtr target)
    {
        if (!running)
            return;
        if (picker is not null)
        {
            picker.Activate();
            return;
        }
        if (!WindowService.IsApplicationWindow(target) || WindowService.IsFullscreen(target))
            return;
        pickerTarget = target;
        var overlay = OverlayHost.Create("Text Snippets", true, 430, 400);
        picker = overlay;
        var column = new DockPanel { Margin = new Thickness(14) };
        var search = new TextBox { ToolTip = "Search snippets", Padding = new Thickness(5), Margin = new Thickness(0, 0, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search snippets");
        DockPanel.SetDock(search, Dock.Top);
        column.Children.Add(search);
        var list = new ListBox();
        column.Children.Add(list);
        void Populate()
        {
            list.Items.Clear();
            var query = search.Text;
            foreach (var snippet in read().TextSnippets.Where(item => item.Trigger.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
                list.Items.Add(new ListBoxItem { Tag = snippet, Content = $";{snippet.Trigger}   {FirstLine(snippet.Text)}" });
            if (list.Items.Count > 0)
                list.SelectedIndex = 0;
        }
        void Select()
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is TextSnippet snippet)
                _ = InsertFromPicker(snippet);
        }
        search.TextChanged += (_, _) => Populate();
        list.MouseDoubleClick += (_, _) => Select();
        overlay.PreviewKeyDown += (_, input) =>
        {
            switch (input.Key)
            {
                case Key.Enter: Select(); break;
                case Key.Escape: ClosePicker(); break;
                case Key.Down:
                case Key.Up:
                    if (list.Items.Count > 0)
                    {
                        list.SelectedIndex = Math.Clamp(list.SelectedIndex + (input.Key == Key.Down ? 1 : -1), 0, list.Items.Count - 1);
                        list.ScrollIntoView(list.SelectedItem);
                    }
                    break;
                default: return;
            }
            input.Handled = true;
        };
        overlay.Closed += (_, _) =>
        {
            if (picker == overlay)
                picker = null;
        };
        overlay.Deactivated += (_, _) => ClosePicker();
        overlay.Content = column;
        Populate();
        overlay.Show();
        overlay.Activate();
        search.Focus();
    }

    private async Task InsertFromPicker(TextSnippet snippet)
    {
        var target = pickerTarget;
        ClosePicker();
        if (WindowService.Foreground != target && !WindowService.Activate(target))
            return;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (!running)
                return;
            if (WindowService.Foreground == target)
            {
                ApplySnippet(target, snippet, 0);
                return;
            }
            await Task.Delay(25);
        }
    }

    private void ClosePicker()
    {
        var overlay = picker;
        picker = null;
        pickerTarget = IntPtr.Zero;
        overlay?.Close();
    }

    public void Dispose()
    {
        running = false;
        ClosePicker();
        StopInline();
        shortcut?.Dispose();
        shortcut = null;
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            panel.Children.Add(Label("Text Snippets", true));
            var open = new Button { Content = "Open Snippet Menu", ToolTip = hotkeys.Describe("snippets.open") };
            open.Click += (_, _) => OpenPicker(panelTarget());
            panel.Children.Add(open);
            AddEditor(panel);
            AddApplications(panel);
            return panel;
        }
    }

    private void AddEditor(StackPanel panel)
    {
        var saved = read().TextSnippets;
        var list = new ComboBox { ItemsSource = saved, DisplayMemberPath = nameof(TextSnippet.Trigger) };
        var trigger = new TextBox { MaxLength = TextSnippet.MaxTriggerLength };
        System.Windows.Automation.AutomationProperties.SetName(trigger, "Snippet trigger");
        var content = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 75, MaxLength = 16384,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(content, "Snippet text");
        var label = Label(string.Empty);
        list.SelectionChanged += (_, _) =>
        {
            var selected = list.SelectedItem as TextSnippet;
            trigger.Text = selected?.Trigger ?? string.Empty;
            content.Text = selected?.Text ?? string.Empty;
            label.Text = string.Empty;
        };
        panel.Children.Add(list);
        panel.Children.Add(Label("Trigger"));
        panel.Children.Add(trigger);
        panel.Children.Add(Label("Text"));
        panel.Children.Add(content);
        panel.Children.Add(Label("Variables: {{date}}, {{time}}, {{datetime}}, {{iso-date}}, {{iso-time}}, {{clipboard}}"));
        var preview = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 100,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        System.Windows.Automation.AutomationProperties.SetName(preview, "Snippet preview");
        content.TextChanged += (_, _) => preview.Visibility = Visibility.Collapsed;
        panel.Children.Add(UtilityUi.Button("Preview Expansion", () =>
        {
            preview.Text = SnippetText.Expand(content.Text, DateTime.Now, () => "[clipboard text]");
            preview.Visibility = Visibility.Visible;
        }));
        panel.Children.Add(preview);
        panel.Children.Add(label);
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var add = new Button { Content = "New" };
        add.Click += (_, _) =>
        {
            list.SelectedIndex = -1;
            trigger.Clear();
            content.Clear();
            trigger.Focus();
        };
        var store = new Button { Content = "Save" };
        store.Click += (_, _) =>
        {
            var name = trigger.Text.Trim();
            if (!TextSnippet.ValidTrigger(name) || string.IsNullOrWhiteSpace(content.Text) || content.Text.Contains('\0'))
            {
                label.Text = "Use 1–30 letters or digits and enter snippet text.";
                return;
            }
            var before = (list.SelectedItem as TextSnippet)?.Trigger;
            var current = read();
            var updated = current.TextSnippets.Where(item => !string.Equals(item.Trigger, before, StringComparison.OrdinalIgnoreCase)).ToList();
            if (updated.Any(item => string.Equals(item.Trigger, name, StringComparison.OrdinalIgnoreCase)))
            {
                label.Text = "This trigger is already in use.";
                return;
            }
            updated.Add(new(name, content.Text));
            save(current with { TextSnippets = updated.OrderBy(item => item.Trigger, StringComparer.OrdinalIgnoreCase).ToList() });
        };
        var remove = new Button { Content = "Delete" };
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem is TextSnippet selected)
            {
                var current = read();
                save(current with { TextSnippets = current.TextSnippets.Where(item => item != selected).ToList() });
            }
        };
        buttons.Children.Add(add);
        buttons.Children.Add(store);
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);
    }

    private void AddApplications(StackPanel panel)
    {
        panel.Children.Add(Label("Inline Expansion", true));
        panel.Children.Add(Label("In allowed apps using the US keyboard layout, type ;trigger and press Tab."));
        foreach (var path in read().SnippetApps.Order(StringComparer.OrdinalIgnoreCase))
        {
            var executable = path;
            var remove = new Button { Content = $"Remove {Path.GetFileNameWithoutExtension(path)}", ToolTip = path };
            remove.Click += (_, _) =>
            {
                var current = read();
                var apps = new HashSet<string>(current.SnippetApps, StringComparer.OrdinalIgnoreCase);
                apps.Remove(executable);
                save(current with { SnippetApps = apps });
            };
            panel.Children.Add(remove);
        }

        var browse = new Button { Content = "Allow Inline Expansion in App…" };
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe" };
            if (dialog.ShowDialog() == true)
            {
                var current = read();
                save(current with { SnippetApps = new HashSet<string>(current.SnippetApps, StringComparer.OrdinalIgnoreCase) { dialog.FileName } });
            }
        };
        panel.Children.Add(browse);
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', '\r')[0];
        return line.Length > 65 ? line[..65] + "…" : line;
    }

    private static TextBlock Label(string text, bool header = false) => new()
    {
        Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4),
        FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal
    };

    private sealed record TypingContext(IntPtr Window, Dictionary<string, TextSnippet> Snippets);

    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
