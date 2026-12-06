using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed record CommandShortcut(string Name, string Target)
{
    internal static bool ValidTarget(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 2048 && !value.Any(char.IsControl) &&
        (IsWebLink(value) || Path.IsPathFullyQualified(value));

    private static bool IsWebLink(string value) => Uri.TryCreate(value, UriKind.Absolute, out var link)
        && link.Scheme is "https" or "http" && !string.IsNullOrEmpty(link.Host);

    internal void Open()
    {
        if (!ValidTarget(Target))
            throw new InvalidOperationException("Choose a file, folder, or HTTP(S) link.");
        if (!IsWebLink(Target) && !File.Exists(Target) && !Directory.Exists(Target))
            throw new FileNotFoundException("The shortcut target is unavailable.");
        UtilityUi.ShellOpen(Target);
    }
}

internal static class CommandShortcuts
{
    internal static FrameworkElement Build(Func<AppSettings> read, Action<AppSettings> save)
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        var list = new ComboBox { DisplayMemberPath = nameof(CommandShortcut.Name), Margin = new Thickness(0, 4, 0, 4) };
        var name = new TextBox { MaxLength = 80 };
        var target = new TextBox { MaxLength = 2048 };
        var status = UtilityUi.Text(string.Empty);
        panel.Children.Add(list);
        panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCommandShortcutsName")));
        panel.Children.Add(name);
        panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCommandShortcutsFileFolderOrLink")));
        panel.Children.Add(target);
        System.Windows.Automation.AutomationProperties.SetName(name, "Shortcut name");
        System.Windows.Automation.AutomationProperties.SetName(target, "Shortcut target");
        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(buttons);
        panel.Children.Add(status);
        void Refresh(string? select = null)
        {
            list.ItemsSource = read().CommandShortcuts.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            list.SelectedItem = list.Items.Cast<CommandShortcut>().FirstOrDefault(item => item.Name == select);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is CommandShortcut item)
            {
                name.Text = item.Name;
                target.Text = item.Target;
            }
        };
        buttons.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("SnippetNew"), () =>
        {
            list.SelectedItem = null;
            name.Clear();
            target.Clear();
            name.Focus();
        }));
        buttons.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityCommandShortcutsChooseFile"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "All files (*.*)|*.*" };
            if (dialog.ShowDialog() == true)
                target.Text = dialog.FileName;
        }));
        buttons.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("IslandDownloadChooseFolder"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (dialog.ShowDialog() == true)
                target.Text = dialog.FolderName;
        }));
        buttons.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("SnippetSave"), () =>
        {
            var label = name.Text.Trim();
            var destination = target.Text.Trim();
            if (label.Length == 0 || label.Any(char.IsControl) || !CommandShortcut.ValidTarget(destination))
            {
                status.Text = "Enter a name and an absolute file path, folder path, or HTTP(S) link.";
                return;
            }
            var editing = list.SelectedItem as CommandShortcut;
            var current = read();
            var updated = current.CommandShortcuts.Where(item => item != editing).ToList();
            if (updated.Count >= 100 || updated.Any(item => string.Equals(item.Name, label, StringComparison.OrdinalIgnoreCase)))
            {
                status.Text = "Use a unique name and keep at most 100 shortcuts.";
                return;
            }
            updated.Add(new(label, destination));
            var profiles = editing is null || editing.Name == label ? current.RadialProfiles :
                current.RadialProfiles.Select(profile => profile with
                {
                    Slots = profile.Slots.Select(slot => slot.IsShortcut && slot.Name == editing.Name
                        ? slot with { Name = label } : slot).Distinct().ToList()
                }).ToList();
            save(current with { CommandShortcuts = updated, RadialProfiles = profiles });
            Refresh(label);
            status.Text = read().CommandShortcuts.Any(item => item.Name == label && item.Target == destination)
                ? "Shortcut saved." : "The shortcut could not be saved.";
        }));
        buttons.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityCommandShortcutsRemove"), () =>
        {
            if (list.SelectedItem is not CommandShortcut item)
                return;
            var current = read();
            save(current with
            {
                CommandShortcuts = current.CommandShortcuts.Where(shortcut => shortcut != item).ToList(),
                RadialProfiles = current.RadialProfiles.Select(profile => profile with
                {
                    Slots = profile.Slots.Where(slot => !slot.IsShortcut || slot.Name != item.Name).ToList()
                }).ToList()
            });
            Refresh();
            name.Clear();
            target.Clear();
        }));
        Refresh();
        return panel;
    }
}
