using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Dako;

internal sealed record RadialSlot(string Name, bool IsShortcut = false)
{
    public string Label => IsShortcut ? $"{Name} · Shortcut" : Name;
}

internal sealed record RadialProfile(Guid Id, string Name, List<RadialSlot> Slots);

internal static class RadialProfiles
{
    internal static bool Valid(AppSettings settings) =>
        settings.RadialProfiles is { Count: <= 20 } profiles &&
        profiles.All(profile => profile is not null && profile.Id != Guid.Empty && ValidName(profile.Name) &&
            profile.Slots is { Count: <= 64 } slots && slots.All(slot => slot is not null && ValidName(slot.Name, 160)) &&
            slots.Distinct().Count() == slots.Count) &&
        profiles.Select(profile => profile.Id).Distinct().Count() == profiles.Count &&
        profiles.Select(profile => profile.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == profiles.Count &&
        (settings.ActiveRadialProfile is null || profiles.Any(profile => profile.Id == settings.ActiveRadialProfile));

    private static bool ValidName(string? name, int max = 80) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= max && !name.Any(char.IsControl);

    internal static QuickAction[] Resolve(RadialProfile profile, IReadOnlyList<QuickAction> tools,
        IReadOnlyList<CommandShortcut> shortcuts)
    {
        var actions = new List<QuickAction>();
        foreach (var slot in profile.Slots)
        {
            if (slot.IsShortcut)
            {
                if (shortcuts.FirstOrDefault(item => item.Name == slot.Name) is { } shortcut)
                    actions.Add(new(shortcut.Name, shortcut.Open, shortcut.Target));
            }
            else if (tools.FirstOrDefault(item => item.Label == slot.Name) is { } action)
                actions.Add(action);
        }
        return actions.ToArray();
    }

    internal static FrameworkElement Build(Func<AppSettings> read, Action<AppSettings> save, IReadOnlyList<QuickAction> tools)
    {
        var root = new StackPanel { Margin = new Thickness(12) };
        var picker = new ComboBox { DisplayMemberPath = nameof(RadialProfile.Name), SelectedValuePath = nameof(RadialProfile.Id) };
        AutomationProperties.SetName(picker, "Saved radial profiles");
        var name = new TextBox { MaxLength = 80 };
        AutomationProperties.SetName(name, "Radial profile name");
        var slots = new ListBox { Height = 120, DisplayMemberPath = nameof(RadialSlot.Label), Style = OverlayHost.ShellStyle("ShellList") };
        AutomationProperties.SetName(slots, "Radial wheel slots");
        var choices = new ComboBox { DisplayMemberPath = nameof(RadialSlot.Label) };
        AutomationProperties.SetName(choices, "Available tools and shortcuts");
        var status = UtilityUi.Text(string.Empty);
        var draft = new List<RadialSlot>();
        Guid? editing = null;
        root.Children.Add(picker);
        root.Children.Add(name);
        root.Children.Add(slots);
        root.Children.Add(choices);
        var edit = new WrapPanel();
        var profiles = new WrapPanel();
        root.Children.Add(edit);
        root.Children.Add(profiles);
        root.Children.Add(status);

        void ShowSlots(int index = -1)
        {
            slots.ItemsSource = draft.ToArray();
            slots.SelectedIndex = index;
        }

        void Load(RadialProfile? profile)
        {
            editing = profile?.Id;
            name.Text = profile?.Name ?? "";
            draft = profile is null ? [] : [.. profile.Slots];
            ShowSlots();
        }

        void Refresh(Guid? selected)
        {
            var current = read();
            picker.ItemsSource = current.RadialProfiles;
            picker.SelectedValue = selected;
            Load(picker.SelectedItem as RadialProfile);
            choices.ItemsSource = tools.Select(tool => new RadialSlot(tool.Label))
                .Concat(current.CommandShortcuts.Select(item => new RadialSlot(item.Name, true))).Distinct().ToArray();
            choices.SelectedIndex = 0;
            status.Text = current.RadialProfiles.FirstOrDefault(profile => profile.Id == current.ActiveRadialProfile) is { } active
                ? $"Active wheel: {active.Name}" : "Active wheel: Default tools";
        }

        picker.SelectionChanged += (_, _) => Load(picker.SelectedItem as RadialProfile);
        edit.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityRadialProfilesAdd"), () =>
        {
            if (choices.SelectedItem is RadialSlot slot && draft.Count < 64 && !draft.Contains(slot))
            {
                draft.Add(slot);
                ShowSlots(draft.Count - 1);
            }
        }));
        edit.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityCommandShortcutsRemove"), () =>
        {
            if (slots.SelectedIndex >= 0)
            {
                draft.RemoveAt(slots.SelectedIndex);
                ShowSlots();
            }
        }));
        void Move(int direction)
        {
            var index = slots.SelectedIndex;
            var next = index + direction;
            if (index < 0 || next < 0 || next >= draft.Count)
                return;
            (draft[index], draft[next]) = (draft[next], draft[index]);
            ShowSlots(next);
        }
        edit.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("TrayMoveEarlier"), () => Move(-1)));
        edit.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("TrayMoveLater"), () => Move(1)));
        profiles.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("SnippetNew"), () => { picker.SelectedIndex = -1; Load(null); name.Focus(); }));
        profiles.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityRadialProfilesSaveAndActivate"), () =>
        {
            var current = read();
            var id = editing ?? Guid.NewGuid();
            var profile = new RadialProfile(id, name.Text.Trim(), [.. draft]);
            var next = current.RadialProfiles.ToList();
            var index = next.FindIndex(item => item.Id == id);
            if (index >= 0) next[index] = profile;
            else next.Add(profile);
            var updated = current with { RadialProfiles = next, ActiveRadialProfile = id };
            if (!Valid(updated) || draft.Count == 0)
            {
                status.Text = "Choose a unique profile name and add at least one slot.";
                return;
            }
            save(updated);
            Refresh(read().ActiveRadialProfile);
        }));
        profiles.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("UtilityRadialProfilesUseDefault"), () =>
        {
            save(read() with { ActiveRadialProfile = null });
            Refresh(editing);
        }));
        profiles.Children.Add((Button)SettingsSchema.Command(Dako.ShellStrings.Text("SnippetDelete"), () =>
        {
            if (editing is not { } id)
                return;
            var current = read();
            save(current with { RadialProfiles = current.RadialProfiles.Where(profile => profile.Id != id).ToList(),
                ActiveRadialProfile = current.ActiveRadialProfile == id ? null : current.ActiveRadialProfile });
            Refresh(read().ActiveRadialProfile);
        }));
        Refresh(read().ActiveRadialProfile);
        return root;
    }
}
