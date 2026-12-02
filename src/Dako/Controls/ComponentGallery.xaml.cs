using System;
using System.Windows.Controls;
using Dako.Motion;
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
        MotionModes.ItemsSource = Enum.GetValues<MotionLevel>();
        MotionModes.SelectedItem = Theme.Environment.Motion;
        MotionModes.SelectionChanged += (_, _) =>
            Theme.Environment.PreviewMotion(MotionModes.SelectedItem is MotionLevel level ? level : null);
        Unloaded += (_, _) => Theme.Environment.PreviewMotion(null);
        MenuButton.SetMenu(() => [new MenuEntry("Selected choice", MenuKind.Radio, Checked: true),
            new MenuEntry("Available choice", MenuKind.Radio), new MenuEntry("Unavailable choice", Enabled: false)]);
        Search.Content = new SearchField("Search sample results");
        foreach (var icon in Enum.GetValues<Dako.Icons.Icon>())
        {
            var sample = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = icon.ToString() };
            foreach (int size in new[] { 16, 20, 24 }) sample.Children.Add(Dako.Icons.IconRegistry.Create(icon, size));
            Icons.Children.Add(sample);
        }
        var sampleMute = new Dako.Icons.IconMorph { Symbol = Dako.Icons.Icon.Sound, Width = 24, Height = 24 };
        sampleMute.SetResourceReference(Dako.Icons.IconMorph.InkProperty, "Label.Primary");
        var mute = new Button { Content = sampleMute, ToolTip = "Toggle sound icon",
            Style = (System.Windows.Style)FindResource("Surface.Action") };
        System.Windows.Automation.AutomationProperties.SetName(mute, "Toggle sound icon");
        mute.Click += (_, _) => sampleMute.Symbol = sampleMute.Symbol == Dako.Icons.Icon.Sound
            ? Dako.Icons.Icon.Mute : Dako.Icons.Icon.Sound;
        Icons.Children.Add(mute);
    }
}
