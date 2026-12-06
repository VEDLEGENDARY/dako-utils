using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Dako.Controls;

internal sealed class MenuCommandResult : WrapPanel
{
    private bool manual;
    public static readonly DependencyProperty QueryProperty = DependencyProperty.Register(nameof(Query), typeof(string),
        typeof(MenuCommandResult), new FrameworkPropertyMetadata(string.Empty, (owner, _) => ((MenuCommandResult)owner).Refresh()));

    public string Query { get => (string)GetValue(QueryProperty); set => SetValue(QueryProperty, value); }

    public MenuCommandResult()
    {
        DataContextChanged += (_, _) => Refresh();
    }

    private void Refresh()
    {
        if (manual) return;
        if (DataContext is QuickAction { Category: QuickCategory.Menus } command)
            Update(command.Title, command.Search, Query.Trim());
        else Children.Clear();
    }

    internal void SetMenu(string path, string? shortcut, string query)
    {
        manual = true;
        Update(path, shortcut, query);
    }

    private void Update(string path, string? shortcut, string query)
    {
        Children.Clear();
        foreach (var part in path.Split(" › ", StringSplitOptions.RemoveEmptyEntries))
            Add(part, query, "Fill.Control");
        if (!string.IsNullOrWhiteSpace(shortcut)) Add(shortcut, string.Empty, "Island.Wash.Active");
    }

    private void Add(string value, string query, string surface)
    {
        var label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(FrameworkElement.StyleProperty, "Type.Caption");
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        int start = query.Length == 0 ? -1 : CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, query, CompareOptions.IgnoreCase);
        if (start < 0) label.Text = value;
        else
        {
            int end = Math.Min(start + query.Length, value.Length);
            label.Inlines.Add(new Run(value[..start]));
            label.Inlines.Add(new Run(value[start..end]) { FontWeight = FontWeights.Bold, TextDecorations = TextDecorations.Underline });
            label.Inlines.Add(new Run(value[end..]));
        }
        var chip = new Border { Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 0, 4, 2), Child = label };
        chip.SetResourceReference(Border.BackgroundProperty, surface);
        chip.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        Children.Add(chip);
    }
}
