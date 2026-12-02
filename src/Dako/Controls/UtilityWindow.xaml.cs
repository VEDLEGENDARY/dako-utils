using System.Windows;
using System.Windows.Controls;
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

    internal FrameworkElement? Toolbar { set => ToolbarSlot.Content = value; }
    internal FrameworkElement? Status { set => StatusSlot.Content = value; }
}
