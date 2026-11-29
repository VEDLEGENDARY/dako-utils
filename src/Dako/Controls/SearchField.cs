using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Icons;

namespace Dako.Controls;

internal sealed class SearchField : Grid
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string),
        typeof(SearchField), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private readonly TextBlock hint;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    internal TextBox Editor { get; }

    internal SearchField() : this(ShellStrings.Text("IslandSearch")) { }

    internal SearchField(string placeholder)
    {
        Height = 28;
        var frame = new Border
        {
            CornerRadius = new CornerRadius(9),
            SnapsToDevicePixels = true
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Fill.Control");
        frame.SetResourceReference(Border.BorderBrushProperty, "Separator");
        frame.SetResourceReference(Border.BorderThicknessProperty, "Focus.Thickness");
        var layout = new DockPanel { Margin = new Thickness(7, 0, 3, 0) };
        frame.Child = layout;
        Children.Add(frame);

        var searchIcon = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        DockPanel.SetDock(searchIcon, Dock.Left);
        layout.Children.Add(searchIcon);

        string clearLabel = ShellStrings.Text("IslandSectionSearchClear");
        var clear = new Button
        {
            Style = ControlTheme.Get("SmallIconButtonStyle"),
            Width = 22,
            Height = 22,
            ToolTip = clearLabel,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(clear, clearLabel);
        DockPanel.SetDock(clear, Dock.Right);
        layout.Children.Add(clear);

        var textArea = new Grid { Margin = new Thickness(4, 0, 3, 0) };
        layout.Children.Add(textArea);
        Editor = new TextBox
        {
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            SelectionOpacity = 1,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent
        };
        AutomationProperties.SetName(Editor, placeholder);
        Editor.SetResourceReference(TextBox.CaretBrushProperty, "Label.Primary");
        Editor.SetResourceReference(TextBox.SelectionBrushProperty, "Accent");
        Editor.SetResourceReference(TextBox.SelectionTextBrushProperty, "Accent.Text");
        hint = new TextBlock
        {
            Text = placeholder,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        textArea.Children.Add(Editor);
        textArea.Children.Add(hint);

        Editor.TextChanged += (_, _) =>
        {
            bool hasText = Editor.Text.Length > 0;
            hint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            clear.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        };
        Editor.SetBinding(TextBox.TextProperty, new Binding(nameof(Text))
        {
            Source = this,
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        clear.Click += (_, _) =>
        {
            Clear();
            Editor.Focus();
        };
        IsKeyboardFocusWithinChanged += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty,
            IsKeyboardFocusWithin ? "Focus.Stroke" : IsEnabled ? "Separator" : "Label.Disabled");
        IsEnabledChanged += (_, _) => UpdateColors();
        UpdateColors();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && ClearFirst())
                e.Handled = true;
        };

        void UpdateColors()
        {
            var outline = !IsEnabled ? "Label.Disabled" : IsKeyboardFocusWithin ? "Focus.Stroke" : "Separator";
            var secondary = IsEnabled ? "Label.Secondary" : "Label.Disabled";
            var primary = IsEnabled ? "Label.Primary" : "Label.Disabled";
            frame.SetResourceReference(Border.BorderBrushProperty, outline);
            hint.SetResourceReference(TextBlock.ForegroundProperty, secondary);
            Editor.SetResourceReference(Control.ForegroundProperty, primary);
            searchIcon.Content = IconRegistry.Create(Icon.Search, 14, secondary);
            clear.Content = IconRegistry.Create(Icon.Close, 14, primary);
        }
    }

    internal void Clear() => Editor.SetCurrentValue(TextBox.TextProperty, "");

    internal bool ClearFirst()
    {
        if (Editor.Text.Length == 0)
            return false;
        Clear();
        return true;
    }
}
