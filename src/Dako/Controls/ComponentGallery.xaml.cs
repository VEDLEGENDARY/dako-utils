using System.Windows.Controls;
using Dako.Menus;
using Dako.Theme;

namespace Dako.Controls;

internal partial class ComponentGallery : UserControl
{
    internal ComponentGallery(ThemeService theme)
    {
        InitializeComponent();
        Themes.ItemsSource = new[] { "System", "Dark", "Light", "High contrast" };
        Themes.SelectedIndex = 0;
        Themes.SelectionChanged += (_, _) => theme.Preview(Themes.SelectedIndex);
        MenuButton.SetMenu(() => [new MenuEntry("Selected choice", MenuKind.Radio, Checked: true),
            new MenuEntry("Available choice", MenuKind.Radio), new MenuEntry("Unavailable choice", Enabled: false)]);
        Search.Content = new SearchField("Search sample results");
    }
}
