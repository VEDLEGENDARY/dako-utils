using System.Windows;
using System.Windows.Controls;
using Dako.Icons;

namespace Dako;

internal partial class IslandControlsPage : UserControl
{
    internal IslandControlsPage(FrameworkElement? music, FrameworkElement? shortcuts, FrameworkElement? mascot,
        bool showEmpty)
    {
        InitializeComponent();
        SetSlot(MusicSlot, music);
        SetSlot(ShortcutSlot, shortcuts);
        SetSlot(MascotSlot, mascot);
        if (music is not null && shortcuts is not null)
            MusicSlot.SetResourceReference(MarginProperty, "Spacing.After8");
        if (mascot is not null && (shortcuts is not null || music is not null || showEmpty))
            MascotSlot.Margin = new Thickness(0, 8, 0, 0);
        if (showEmpty)
        {
            EmptyIcon.Content = IconRegistry.Create(Icon.Tools, 26, "Island.LabelSecondary");
            EmptyState.Visibility = Visibility.Visible;
        }
    }

    private static void SetSlot(ContentPresenter slot, FrameworkElement? content)
    {
        slot.Content = content;
        slot.Visibility = content is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
