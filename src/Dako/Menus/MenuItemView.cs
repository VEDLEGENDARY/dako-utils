using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako.Menus;

internal sealed class MenuItemView : Button
{
    private static readonly ControlTemplate ItemTemplate = CreateTemplate();
    private readonly TextBlock? shortcut;

    internal MenuItemView(MenuEntry entry, bool hasIcons, bool hasSubmenus)
    {
        Entry = entry;
        Height = 24;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        Focusable = false;
        IsEnabled = entry.Enabled;
        Template = ItemTemplate;
        AutomationProperties.SetName(this, entry.Title ?? "");
        AutomationProperties.SetAcceleratorKey(this, entry.Shortcut ?? "");
        if (entry.Mnemonic is char mnemonic)
            AutomationProperties.SetAccessKey(this, $"Alt+{mnemonic}");
        if (entry.Kind is MenuKind.Check or MenuKind.Radio)
            AutomationProperties.SetItemStatus(this, entry.Checked ? "Checked" : "Unchecked");

        var row = new DockPanel { Margin = new Thickness(5, 0, 5, 0) };
        AddLeft(new TextBlock { Text = entry.Checked ? entry.Kind == MenuKind.Radio ? "●" : "✓" : "",
            Width = 18, VerticalAlignment = VerticalAlignment.Center });
        if (hasIcons)
            AddLeft(new TextBlock { Text = entry.Icon, Width = 20, FontSize = 14,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center });
        if (hasSubmenus)
            AddRight(new TextBlock { Text = entry.HasSubmenu ? "›" : "", Width = 10, FontSize = 16,
                TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrEmpty(entry.Shortcut))
        {
            shortcut = new TextBlock { Text = entry.Shortcut, Margin = new Thickness(24, 0, hasSubmenus ? 5 : 0, 0),
                VerticalAlignment = VerticalAlignment.Center };
            AddRight(shortcut);
        }
        row.Children.Add(new MiddleEllipsisText(entry.Title ?? "") { VerticalAlignment = VerticalAlignment.Center });
        Content = row;
        Highlight(false);

        void AddLeft(UIElement child)
        {
            DockPanel.SetDock(child, Dock.Left);
            row.Children.Add(child);
        }
        void AddRight(UIElement child)
        {
            DockPanel.SetDock(child, Dock.Right);
            row.Children.Add(child);
        }
    }

    internal MenuEntry Entry { get; }

    internal void Highlight(bool selected, bool keyboard = false)
    {
        if (selected)
            SetResourceReference(BackgroundProperty, "Selection.Menu");
        else
            Background = Brushes.Transparent;
        SetResourceReference(ForegroundProperty, selected ? "Accent.Text" : Entry.Enabled ? "Label.Primary" : "Label.Disabled");
        if (shortcut is not null)
            shortcut.SetResourceReference(TextBlock.ForegroundProperty,
                selected ? "Accent.Text" : Entry.Enabled ? "Label.Secondary" : "Label.Disabled");
        if (selected && keyboard)
        {
            SetResourceReference(BorderBrushProperty, "Focus.Stroke");
            SetResourceReference(BorderThicknessProperty, "Focus.Thickness");
        }
        else
        {
            BorderBrush = Brushes.Transparent;
            BorderThickness = new Thickness(0);
        }
    }

    private static ControlTemplate CreateTemplate()
    {
        var layout = new FrameworkElementFactory(typeof(Grid));
        var plate = new FrameworkElementFactory(typeof(Border));
        plate.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        Bind(plate, Border.BackgroundProperty, nameof(Background));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        plate.AppendChild(content);
        layout.AppendChild(plate);
        var focus = new FrameworkElementFactory(typeof(Border));
        focus.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        focus.SetValue(IsHitTestVisibleProperty, false);
        Bind(focus, Border.BorderBrushProperty, nameof(BorderBrush));
        Bind(focus, Border.BorderThicknessProperty, nameof(BorderThickness));
        layout.AppendChild(focus);
        return new ControlTemplate(typeof(Button)) { VisualTree = layout };

        static void Bind(FrameworkElementFactory element, DependencyProperty property, string name) =>
            element.SetBinding(property, new System.Windows.Data.Binding(name)
            { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
    }
}
