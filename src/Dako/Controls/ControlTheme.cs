using System;
using System.Windows;
using System.Windows.Controls;

namespace Dako.Controls;

internal static class ControlTheme
{
    private static ResourceDictionary? dictionary;

    internal static Style Get(string key)
    {
        dictionary ??= new ResourceDictionary
        {
            Source = new Uri("/Dako;component/Controls/ControlTheme.xaml", UriKind.Relative)
        };
        return (Style)dictionary[key];
    }
}

internal static class Lift
{
    internal static void SetEnabled(Button button, bool enabled) => IslandButtonMotion.SetEnabled(button, enabled);
}
