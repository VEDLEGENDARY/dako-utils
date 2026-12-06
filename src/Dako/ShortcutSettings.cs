using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dako.Controls;

namespace Dako;

internal static class ShortcutSettings
{
    internal static FrameworkElement Create(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save)
    {
        var rows = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var globalReset = (Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityShortcutSettingsResetAllShortcuts"), () => save(read() with { Shortcuts = new() }));
        globalReset.HorizontalAlignment = HorizontalAlignment.Right;
        rows.Children.Add(globalReset);
        foreach (var entry in hotkeys.List())
        {
            var row = new DockPanel();
            var reset = new Button { Content = "Reset", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(4, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(reset, $"Reset {entry.Caption} shortcut");
            reset.Click += (_, _) => Set(entry.Id, null, read, save);
            DockPanel.SetDock(reset, Dock.Right);
            row.Children.Add(reset);

            var off = new Button { Content = "Off", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(4, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(off, $"Turn off {entry.Caption} shortcut");
            off.IsEnabled = entry.Current.Key != 0;
            off.Click += (_, _) => Set(entry.Id, HotkeyChord.Disabled, read, save);
            DockPanel.SetDock(off, Dock.Right);
            row.Children.Add(off);

            var editor = new TextBox
            {
                Text = entry.Current.Name, IsReadOnly = true, Width = 130, IsReadOnlyCaretVisible = false,
                ToolTip = entry.Current.Key != 0 && !entry.Available ? "Unavailable or reserved. Press a new chord here." : "Press a new chord here.",
                VerticalContentAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
            };
            System.Windows.Automation.AutomationProperties.SetName(editor, entry.Caption + " shortcut");
            var caps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var keyCap in entry.Current.Name.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                caps.Children.Add(new KeyCap(keyCap) { Margin = new Thickness(3, 0, 0, 0) });
            var record = (Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityShortcutSettingsRecord"), () =>
            {
                editor.Visibility = Visibility.Visible;
                caps.Visibility = Visibility.Collapsed;
                editor.Focus();
            });
            System.Windows.Automation.AutomationProperties.SetName(record, $"Record {entry.Caption} shortcut");
            DockPanel.SetDock(record, Dock.Right);
            row.Children.Add(record);
            DockPanel.SetDock(caps, Dock.Right);
            row.Children.Add(caps);
            editor.GotKeyboardFocus += (_, _) =>
            {
                hotkeys.BeginCapture();
                editor.Text = "Press shortcut…";
                editor.SetResourceReference(Control.BorderBrushProperty, "Accent");
            };
            editor.LostKeyboardFocus += (_, _) =>
            {
                hotkeys.EndCapture();
                editor.Text = entry.Current.Name;
                editor.Visibility = Visibility.Collapsed;
                caps.Visibility = Visibility.Visible;
            };
            editor.PreviewKeyDown += (_, input) =>
            {
                var key = input.Key == Key.System ? input.SystemKey : input.Key;
                var modifiers = Keyboard.Modifiers;
                if (key is Key.Tab or Key.Escape && modifiers == ModifierKeys.None)
                    return;
                input.Handled = true;
                if (modifiers == ModifierKeys.None || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                    or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None)
                    return;
                var chord = new HotkeyChord((uint)modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
                if (chord.Valid && chord.Key != 0)
                {
                    hotkeys.EndCapture();
                    Set(entry.Id, chord, read, save);
                }
            };
            DockPanel.SetDock(editor, Dock.Right);
            row.Children.Add(editor);
            row.Children.Add(new TextBlock
            {
                Text = entry.Caption + (!entry.Available && entry.Current.Key != 0 ? " (unavailable)" : ""),
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            });
            rows.Children.Add(new Border
            {
                Style = OverlayHost.ShellStyle("SettingsCard"), Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 5), Child = row
            });
        }
        if (rows.Children.Count == 1)
            rows.Children.Add(new TextBlock { Text = "Install a feature with a shortcut to customize it here." });
        return new ScrollViewer
        {
            Content = rows, Style = OverlayHost.ShellStyle("IslandScrollViewer"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    private static void Set(string id, HotkeyChord? chord, Func<AppSettings> read, Action<AppSettings> save)
    {
        var current = read();
        var next = new Dictionary<string, HotkeyChord>(current.Shortcuts);
        if (chord is null)
            next.Remove(id);
        else
            next[id] = chord;
        save(current with { Shortcuts = next });
    }
}
