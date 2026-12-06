using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal static class PanelLayout
{
    internal static void AddDocked(this DockPanel panel, UIElement element, Dock edge)
    {
        DockPanel.SetDock(element, edge);
        panel.Children.Add(element);
    }

    internal static void AddToColumn(this Grid grid, UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }
}
