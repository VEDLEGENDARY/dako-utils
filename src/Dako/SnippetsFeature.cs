using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dako.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class SnippetsFeature(InputHookService hooks, HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save,
    Func<IntPtr> panelTarget) : IFeature
{
    internal const string Id = "text-snippets";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private IDisposable? subscription;
    private IDisposable? foreground;
    private Window? picker;
    private IntPtr pickerTarget;
    private bool running;
    private readonly SnippetTrigger triggerState = new(TextSnippet.MaxTriggerLength);
    private bool swallowTab;
    private IntPtr typingWindow;
    private long lastCharacter;
    private TypingContext? context;

    public void Start(FeatureContext feature)
    {
        running = true;
        try { feature.Own(hotkeys.Register("snippets.open", Text("SnippetOpen"), 3, 0x4B, () => OpenPicker(WindowService.Foreground))); }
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
        var windows = WindowCatalog.WatchForeground(SetTypingContext);
        try
        {
            subscription = hooks.Subscribe(HandleKey, ResetOnClick, mouseMoves: false);
            foreground = windows;
        }
        catch
        {
            windows.Dispose();
            Volatile.Write(ref context, null);
            throw;
        }
    }

    private void SetTypingContext(IntPtr window)
    {
        TypingContext? next = null;
        var settings = read();
        if (WindowService.IsApplicationWindow(window) && !WindowService.IsFullscreen(window) &&
            WindowAppInfo.Executable(WindowService.ProcessId(window)) is { } executable &&
            settings.SnippetApps.Contains(executable, StringComparer.OrdinalIgnoreCase))
        {
            next = new(window, settings.TextSnippets.ToDictionary(item => item.Trigger, StringComparer.OrdinalIgnoreCase));
        }
        Volatile.Write(ref context, next);
    }

    private bool ResetOnClick(InputHookService.InputEvent mouse)
    {
        if (triggerState.Collecting && (mouse.Flags & 1) == 0 && mouse.Message is 0x201 or 0x204 or 0x207 or 0x20B)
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
        if (key.Code is 0x10 or 0xA0 or 0xA1)
            return false;
        bool control = InputInjection.Held(0x11);
        bool alt = InputInjection.Held(0x12);
        bool altGr = control && InputInjection.Held(0xA5) && !InputInjection.Held(0xA4) && !InputInjection.Held(0xA3);
        bool command = ((control || alt) && !altGr) || InputInjection.Held(0x5B) || InputInjection.Held(0x5C);
        var now = Environment.TickCount64;
        if (target.Window != typingWindow || command || now - lastCharacter > 3000)
            ClearTrigger();
        if (command)
            return false;

        var layout = KeyboardLayout(target.Window);
        if (layout != typingLayout && triggerState.Collecting)
            ClearTrigger();
        if (key.Code == 0x09)
        {
            var prefix = triggerState.Take();
            ClearTrigger();
            if (prefix is null || altGr || InputInjection.Held(0x10) || !target.Snippets.TryGetValue(prefix, out var snippet))
                return false;

            swallowTab = true;
            ui.BeginInvoke(() =>
            {
                if (ReferenceEquals(Volatile.Read(ref context), target) && KeyboardLayout(target.Window) == layout)
                    ApplySnippet(target.Window, snippet, prefix.Length + 1);
            }, DispatcherPriority.Input);
            return true;
        }

        bool keepingTrigger = key.Code == 0x08 && !altGr ? triggerState.Backspace() : triggerState.Feed(TranslateKey(key, layout, altGr));
        if (!keepingTrigger)
        {
            ClearTrigger();
            return false;
        }
        lastCharacter = now;
        typingWindow = target.Window;
        typingLayout = layout;
        return false;
    }

    private void ClearTrigger()
    {
        triggerState.Reset();
        typingWindow = IntPtr.Zero;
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

    private IntPtr typingLayout;
    private readonly byte[] keyState = new byte[256];
    private readonly char[] translatedKey = new char[8];

    private static IntPtr KeyboardLayout(IntPtr window)
    {
        var thread = GetWindowThreadProcessId(window, out _);
        return thread == 0 ? IntPtr.Zero : GetKeyboardLayout(thread);
    }

    private char TranslateKey(InputHookService.InputEvent key, IntPtr layout, bool altGr)
    {
        const int shift = 0x10;
        const int control = 0x11;
        const int alt = 0x12;
        const int caps = 0x14;
        const int leftControl = 0xA2;
        const int rightAlt = 0xA5;
        const uint preserveKeyboardState = 4;
        if (layout == IntPtr.Zero || key.Code is < 0x20 or > 0xfe)
            return '\0';
        keyState[shift] = InputInjection.Held(shift) ? (byte)0x80 : (byte)0;
        keyState[caps] = (byte)(GetKeyState(caps) & 1);
        keyState[control] = keyState[leftControl] = keyState[alt] = keyState[rightAlt] = altGr ? (byte)0x80 : (byte)0;
        var code = (uint)key.Code;
        var scan = key.ScanCode != 0 ? key.ScanCode : MapVirtualKeyEx(code, 0, layout);
        var count = ToUnicodeEx(code, scan, keyState, translatedKey, translatedKey.Length, preserveKeyboardState, layout);
        var character = SnippetTrigger.SingleCharacter(count, translatedKey[0]);
        if (!altGr || character == '\0')
            return character;
        var mapping = VkKeyScanExW(character, layout);
        return mapping != -1 && (mapping & 0xff) == key.Code && (mapping & 0x600) == 0x600 ? character : '\0';
    }

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ToUnicodeEx(uint code, uint scan, byte[] state, [Out] char[] text, int length, uint flags, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern short VkKeyScanExW(char character, IntPtr layout);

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
        var overlay = OverlayHost.Create(Text("FeatureSnippets"), true, 430, 400);
        picker = overlay;
        UtilityUi.ApplyTheme(overlay.Resources);
        var column = new DockPanel { Margin = new Thickness(14) };
        var search = new SearchField(Text("SnippetSearch"));
        search.SetResourceReference(FrameworkElement.MarginProperty, "Spacing.After8");
        DockPanel.SetDock(search, Dock.Top);
        column.Children.Add(search);
        var list = new ListBox();
        list.SetResourceReference(Control.StyleProperty, "ShellList");
        AutomationProperties.SetName(list, Text("SnippetResults"));
        var emptyText = UtilityUi.Text("");
        var empty = new Border { Child = emptyText, VerticalAlignment = VerticalAlignment.Top };
        empty.SetResourceReference(Border.StyleProperty, "Surface.Empty");
        AutomationProperties.SetLiveSetting(emptyText, AutomationLiveSetting.Polite);
        var results = new Grid();
        results.Children.Add(list);
        results.Children.Add(empty);
        column.Children.Add(results);
        void Populate()
        {
            var previous = (list.SelectedItem as ListBoxItem)?.Tag as TextSnippet;
            list.Items.Clear();
            var query = search.Editor.Text.Trim();
            var available = read().TextSnippets;
            foreach (var snippet in available.Where(item => item.Trigger.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            {
                var row = new ListBoxItem { Tag = snippet, Content = $";{snippet.Trigger}   {FirstLine(snippet.Text)}" };
                list.Items.Add(row);
                if (snippet == previous) list.SelectedItem = row;
            }
            if (list.SelectedIndex < 0 && list.Items.Count > 0)
                list.SelectedIndex = 0;
            empty.Visibility = list.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Visibility = list.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            emptyText.Text = Text(available.Count == 0 ? "SnippetEmpty" : "SnippetNoMatches");
        }
        void Select()
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is TextSnippet snippet)
                _ = InsertFromPicker(snippet);
        }
        search.Editor.TextChanged += (_, _) => Populate();
        list.MouseDoubleClick += (_, _) => Select();
        overlay.PreviewKeyDown += (_, input) =>
        {
            switch (input.Key)
            {
                case Key.Enter: Select(); break;
                case Key.Escape:
                    if (!search.ClearFirst()) ClosePicker();
                    break;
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
        search.Editor.Focus();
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
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            panel.Children.Add(Label(Text("FeatureSnippets"), true));
            var open = UtilityUi.Button(Text("SnippetOpen"), () => OpenPicker(panelTarget()));
            open.ToolTip = hotkeys.Describe("snippets.open");
            panel.Children.Add(open);
            AddEditor(panel);
            AddApplications(panel);
            return panel;
        }
    }

    private void AddEditor(StackPanel panel)
    {
        var list = new ComboBox { ItemsSource = read().TextSnippets, DisplayMemberPath = nameof(TextSnippet.Trigger) };
        AutomationProperties.SetName(list, Text("SnippetSavedList"));
        var trigger = new TextBox { MaxLength = TextSnippet.MaxTriggerLength };
        AutomationProperties.SetName(trigger, Text("SnippetTrigger"));
        var content = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 75, MaxLength = 16384,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetName(content, Text("SnippetBody"));
        var label = Label(string.Empty);
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        list.SelectionChanged += (_, _) =>
        {
            var selected = list.SelectedItem as TextSnippet;
            trigger.Text = selected?.Trigger ?? string.Empty;
            content.Text = selected?.Text ?? string.Empty;
            label.Text = string.Empty;
        };
        panel.Children.Add(Label(Text("SnippetSavedList")));
        panel.Children.Add(list);
        panel.Children.Add(Label(Text("SnippetTrigger")));
        panel.Children.Add(trigger);
        panel.Children.Add(Label(Text("SnippetBody")));
        panel.Children.Add(content);
        panel.Children.Add(Label(Text("SnippetVariables")));
        var preview = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 100,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(preview, Text("SnippetPreview"));
        content.TextChanged += (_, _) => preview.Visibility = Visibility.Collapsed;
        panel.Children.Add(UtilityUi.Button(Text("SnippetShowPreview"), () =>
        {
            preview.Text = SnippetText.Expand(content.Text, DateTime.Now, () => Text("SnippetClipboardPlaceholder"));
            preview.Visibility = Visibility.Visible;
        }));
        panel.Children.Add(preview);
        panel.Children.Add(label);
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var add = UtilityUi.Button(Text("SnippetNew"), () =>
        {
            list.SelectedIndex = -1;
            trigger.Clear();
            content.Clear();
            trigger.Focus();
            label.Text = "";
        });
        var store = UtilityUi.Button(Text("SnippetSave"), () =>
        {
            var name = trigger.Text.Trim();
            var body = content.Text;
            if (!TextSnippet.ValidTrigger(name) || string.IsNullOrWhiteSpace(body) || body.Contains('\0'))
            {
                label.Text = Text("SnippetInvalid");
                return;
            }
            var before = (list.SelectedItem as TextSnippet)?.Trigger;
            var current = read();
            var updated = current.TextSnippets.Where(item => !string.Equals(item.Trigger, before, StringComparison.OrdinalIgnoreCase)).ToList();
            if (updated.Any(item => string.Equals(item.Trigger, name, StringComparison.OrdinalIgnoreCase)))
            {
                label.Text = Text("SnippetDuplicate");
                return;
            }
            updated.Add(new(name, body));
            save(current with { TextSnippets = updated.OrderBy(item => item.Trigger, StringComparer.OrdinalIgnoreCase).ToList() });
            var accepted = read().TextSnippets;
            if (accepted.FirstOrDefault(item => item.Trigger == name && item.Text == body) is { } snippet)
            {
                list.ItemsSource = accepted;
                list.SelectedItem = snippet;
                label.Text = Text("SnippetSaved");
            }
        });
        var remove = UtilityUi.Button(Text("SnippetDelete"), () =>
        {
            if (list.SelectedItem is TextSnippet selected)
            {
                var current = read();
                save(current with { TextSnippets = current.TextSnippets.Where(item => item != selected).ToList() });
                var accepted = read().TextSnippets;
                if (accepted.Contains(selected)) return;
                list.ItemsSource = accepted;
                list.SelectedIndex = -1;
                trigger.Clear();
                content.Clear();
                label.Text = Text("SnippetDeleted");
                trigger.Focus();
            }
        });
        buttons.Children.Add(add);
        buttons.Children.Add(store);
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);
    }

    private void AddApplications(StackPanel panel)
    {
        panel.Children.Add(Label(Text("SnippetInline"), true));
        panel.Children.Add(Label(Text("SnippetInlineHint")));
        var applications = new StackPanel();
        panel.Children.Add(applications);
        var browse = new Button { Content = Text("SnippetAllowApp"), Margin = new Thickness(2) };
        browse.SetResourceReference(FrameworkElement.StyleProperty, "Surface.Action");
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Text("SnippetApplicationFilter") + "|*.exe" };
            if (dialog.ShowDialog() == true)
            {
                var current = read();
                save(current with { SnippetApps = new HashSet<string>(current.SnippetApps, StringComparer.OrdinalIgnoreCase) { dialog.FileName } });
                UpdateApplications();
            }
        };
        panel.Children.Add(browse);
        UpdateApplications();

        void UpdateApplications()
        {
            applications.Children.Clear();
            foreach (var path in read().SnippetApps.Order(StringComparer.OrdinalIgnoreCase))
            {
                var remove = UtilityUi.Button(string.Format(Text("SnippetDisallowApp"), Path.GetFileNameWithoutExtension(path)), () =>
                {
                    var current = read();
                    var apps = new HashSet<string>(current.SnippetApps, StringComparer.OrdinalIgnoreCase);
                    apps.Remove(path);
                    save(current with { SnippetApps = apps });
                    if (read().SnippetApps.Contains(path)) return;
                    UpdateApplications();
                    browse.Focus();
                });
                remove.ToolTip = path;
                applications.Children.Add(remove);
            }
        }
    }

    private static string FirstLine(string text)
    {
        int end = text.AsSpan().IndexOfAny('\n', '\r');
        int length = end < 0 ? text.Length : end;
        return length > 65 ? text[..65] + "…" : text[..length];
    }

    private static TextBlock Label(string text, bool header = false) => UtilityUi.Text(text, header ? 17 : 12);

    private sealed record TypingContext(IntPtr Window, Dictionary<string, TextSnippet> Snippets);

    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
