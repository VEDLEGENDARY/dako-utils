using System;
using System.Windows;

namespace Dako;

internal static class QuickSurfaceTheme
{
    private static ResourceDictionary? styles;

    internal static Style Style(string key)
    {
        styles ??= new() { Source = new Uri("/Dako;component/QuickSurfaceTheme.xaml", UriKind.Relative) };
        return (Style)styles[key];
    }
}
