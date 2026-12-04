using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Dako.Controls;

namespace Dako;

internal static class SettingsSchema
{
    internal sealed record Row(string Title, Func<FrameworkElement> Create, string? Detail = null, string? Keywords = null);
    internal sealed record Section(string? Title, IReadOnlyList<Row> Rows, Func<FrameworkElement>? Preview = null);
    private static readonly DependencyProperty KeywordsProperty = DependencyProperty.RegisterAttached(
        "Keywords", typeof(string), typeof(SettingsSchema));
    private static readonly DependencyProperty TitleProperty = DependencyProperty.RegisterAttached(
        "Title", typeof(string), typeof(SettingsSchema));

    internal static string? Title(FrameworkElement control) => (string?)control.GetValue(TitleProperty);
    internal static string Keywords(FrameworkElement control) => (string?)control.GetValue(KeywordsProperty) ?? "";

    internal static Row Action(string title, Action run, string? detail = null, string? keywords = null, string? shortcut = null) =>
        new(title, () =>
        {
            var button = UtilityUi.Button(title, run);
            button.ToolTip = shortcut;
            return button;
        }, detail, keywords);

    internal static Row Toggle(string title, bool value, Action<bool> update, string? detail = null, string? keywords = null) =>
        new(title, () => UtilityUi.Toggle(title, value, update), detail, keywords);

    internal static CheckBox ToggleControl(string title, bool value, Action<bool> update) =>
        (CheckBox)Make(Toggle(title, value, update, keywords: title));

    internal static Row Segmented(string title, IReadOnlyList<string> items, int selected, Action<int> update,
        Func<int, string>? shortLabel = null) =>
        new(title, () =>
        {
            var control = new SegmentedControl();
            if (shortLabel is null) control.ItemsSource = items;
            else
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var segment = new ListBoxItem { Content = shortLabel(i), ToolTip = items[i] };
                    System.Windows.Automation.AutomationProperties.SetName(segment, items[i]);
                    control.Items.Add(segment);
                }
            }
            control.SelectedIndex = selected;
            System.Windows.Automation.AutomationProperties.SetName(control, title);
            control.SelectionChanged += (_, _) => { if (control.SelectedIndex >= 0) update(control.SelectedIndex); };
            return control;
        });

    internal static Row Slider(string title, double value, Action<double> update) => new(title, () =>
    {
        var control = new ModuleSlider { Value = value };
        System.Windows.Automation.AutomationProperties.SetName(control, title);
        control.ValueChanged += (_, _) => update(control.Value);
        return control;
    });

    internal static Row Info(string title) => new(title, () => UtilityUi.Text(title));

    internal static Row Choice<T>(string title, IReadOnlyList<T> items, T selected, Func<T, string> label, Action<T> update,
        Func<T>? saved = null) =>
        new(title, () =>
        {
            var control = new ComboBox();
            foreach (var item in items) control.Items.Add(label(item));
            Select(selected);
            System.Windows.Automation.AutomationProperties.SetName(control, title);
            control.SelectionChanged += SaveSelection;
            return control;

            void Select(T value)
            {
                int index = 0;
                while (index < items.Count && !EqualityComparer<T>.Default.Equals(items[index], value)) index++;
                control.SelectedIndex = index < items.Count ? index : -1;
            }

            void SaveSelection(object sender, SelectionChangedEventArgs args)
            {
                if (control.SelectedIndex < 0 || args.OriginalSource != control) return;
                update(items[control.SelectedIndex]);
                if (saved is null) return;
                control.SelectionChanged -= SaveSelection;
                try { Select(saved()); }
                finally { control.SelectionChanged += SaveSelection; }
            }
        });

    internal static FrameworkElement Rows(params Row[] rows) => Render(new Section(null, rows));

    internal static FrameworkElement Render(params Section[] sections)
    {
        if (sections is [{ Title: null, Preview: null, Rows: [var row] }] && row.Detail is null)
            return Make(row);
        var stack = new StackPanel();
        foreach (var section in sections)
        {
            if (section.Title is not null) stack.Children.Add(UtilityUi.Text(section.Title, 17));
            if (section.Preview is not null) stack.Children.Add(section.Preview());
            foreach (var entry in section.Rows)
            {
                stack.Children.Add(Make(entry));
                if (entry.Detail is not null) stack.Children.Add(UtilityUi.Text(entry.Detail, 11));
            }
        }
        return stack;
    }

    internal static FrameworkElement Command(string title, Action run) =>
        Render(new Section(null, [Action(title, run, keywords: title)]));

    private static FrameworkElement Make(Row row)
    {
        var control = row.Create();
        control.SetValue(TitleProperty, row.Title);
        control.SetValue(KeywordsProperty, string.Join(" ", row.Title, row.Detail, row.Keywords));
        if (row.Detail is not null) System.Windows.Automation.AutomationProperties.SetHelpText(control, row.Detail);
        return control;
    }

    internal static FrameworkElement IslandPreview()
    {
        bool compact = false, attached = false, rounded = false;
        var host = new ContentControl();
        void Update() => host.Content = FeaturePreview.Island(compact, attached, rounded);
        Update();
        return new Card { Child = Render(new Section(null,
        [
            Toggle(ShellStrings.Text("IslandCompactSetting"), compact, value => { compact = value; Update(); }),
            Toggle(ShellStrings.Text("IslandAttachedNotch"), attached, value => { attached = value; Update(); }),
            Toggle(ShellStrings.Text("RoundedGlass"), rounded, value => { rounded = value; Update(); })
        ], () => host)) };
    }
}
