using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;

namespace Dako.Controls;

internal partial class UtilityWindow : UserControl
{
    internal UtilityWindow(FrameworkElement header, FrameworkElement body, bool document = false)
    {
        InitializeComponent();
        HeaderSlot.Content = header;
        BodySlot.Content = body;
        if (document)
        {
            Surface.Background = Brushes.Transparent;
            Surface.BorderThickness = new Thickness(0);
        }
    }

    internal static FrameworkElement Create(Window window, FrameworkElement body)
    {
        var header = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(15, 6, 11, 3), Height = 32 };
        var close = UtilityUi.Button(ShellStrings.Text("UtilityCloseGlyph"), window.Close);
        close.ToolTip = ShellStrings.Text("WindowCaptionClose");
        AutomationProperties.SetName(close, close.ToolTip + " " + window.Title);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var title = new TextBlock { Text = window.Title, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(FrameworkElement.StyleProperty, "Type.Title");
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, args) =>
        {
            if (!close.IsMouseOver && args.ButtonState == MouseButtonState.Pressed) window.DragMove();
        };
        return new UtilityWindow(header, body);
    }

    internal FrameworkElement? Toolbar { set => ToolbarSlot.Content = value; }
    internal FrameworkElement? Status { set => StatusSlot.Content = value; }
}
