using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako.Icons;

internal enum Icon
{
    Search, Close, Menu, ChevronRight, ChevronUpDown, Check, Wifi, Bluetooth, Hotspot,
    Sound, Mute, Brightness, Focus, Moon, Battery, Settings, Desktop, Keyboard, Display,
    Layout, Capture, Region, Window, Video, Record, Clipboard, Clock, Pin, Apps, Tools,
    Network, Power, Info, ArrowUp, ArrowDown, Folder, File, Location
}

internal static class IconRegistry
{
    private static readonly IReadOnlyDictionary<Icon, StreamGeometry> Geometries =
        new Dictionary<Icon, StreamGeometry>
        {
            [Icon.Search] = Parse("M15.95,15.95 L21,21 M18,10.5 A7.5,7.5 0 1 1 3,10.5 A7.5,7.5 0 1 1 18,10.5"),
            [Icon.Close] = Parse("M6,6 L18,18 M18,6 L6,18"),
            [Icon.Menu] = Parse("M4,6 H20 M4,12 H20 M4,18 H20"),
            [Icon.ChevronRight] = Parse("M9,5 L16,12 9,19"),
            [Icon.ChevronUpDown] = Parse("M8,9 L12,5 16,9 M8,15 L12,19 16,15"),
            [Icon.Check] = Parse("M4,12 L9,17 20,6"),
            [Icon.Wifi] = Parse("M2,8 Q12,0 22,8 M5,12 Q12,6 19,12 M8,16 Q12,12 16,16 M11.5,20 H12.5"),
            [Icon.Bluetooth] = Parse("M6,6 L18,18 12,22 V2 L18,6 6,18"),
            [Icon.Hotspot] = Parse("M5,5 Q-1,12 5,19 M19,5 Q25,12 19,19 M8,8 Q4,12 8,16 M16,8 Q20,12 16,16 M12,11.5 V12.5"),
            [Icon.Sound] = Parse("M3,9 H7 L12,5 V19 L7,15 H3 Z M16,9 Q19,12 16,15 M19,6 Q25,12 19,18"),
            [Icon.Mute] = Parse("M3,9 H7 L12,5 V19 L7,15 H3 Z M16,10 L21,15 M21,10 L16,15"),
            [Icon.Brightness] = Parse("M12,3 V5 M12,19 V21 M3,12 H5 M19,12 H21 M5.6,5.6 L7,7 M17,17 L18.4,18.4 M5.6,18.4 L7,17 M17,7 L18.4,5.6 M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12"),
            [Icon.Focus] = Parse("M9,4 H4 V9 M15,4 H20 V9 M4,15 V20 H9 M20,15 V20 H15 M14.5,12 A2.5,2.5 0 1 1 9.5,12 A2.5,2.5 0 1 1 14.5,12"),
            [Icon.Moon] = Parse("M21,14 A9,9 0 1 1 10,3 A8,8 0 0 0 21,14 Z"),
            [Icon.Battery] = Parse("M3,7 H19 V17 H3 Z M22,10 V14 M6,10 H14 V14 H6 Z"),
            [Icon.Settings] = Parse("M10,3 H14 L15,6 18,7 21,8 V11 L19,13 V19 L16,21 13,19 H11 L8,21 5,19 V13 L3,11 V8 L6,7 9,6 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12"),
            [Icon.Desktop] = Parse("M3,4 H21 V16 H3 Z M8,21 H16 M12,16 V21"),
            [Icon.Keyboard] = Parse("M2,6 H22 V18 H2 Z M5,10 H7 M9,10 H11 M13,10 H15 M17,10 H19 M5,14 H7 M9,14 H19"),
            [Icon.Display] = Parse("M3,4 H21 V17 H3 Z M10,20 H14 M3,14 H21"),
            [Icon.Layout] = Parse("M3,4 H21 V20 H3 Z M11,4 V20 M11,12 H21"),
            [Icon.Capture] = Parse("M3,7 H7 L9,4 H15 L17,7 H21 V20 H3 Z M16,13 A4,4 0 1 1 8,13 A4,4 0 1 1 16,13"),
            [Icon.Region] = Parse("M8,4 H4 V8 M16,4 H20 V8 M4,16 V20 H8 M20,16 V20 H16 M12,8 V16 M8,12 H16"),
            [Icon.Window] = Parse("M3,4 H21 V20 H3 Z M3,8 H21 M6,6 H7 M9,6 H10"),
            [Icon.Video] = Parse("M3,6 H15 V18 H3 Z M15,10 L21,7 V17 L15,14"),
            [Icon.Record] = Parse("M20,12 A8,8 0 1 1 4,12 A8,8 0 1 1 20,12 M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12"),
            [Icon.Clipboard] = Parse("M8,5 H4 V21 H20 V5 H16 M8,3 H16 V7 H8 Z M8,11 H16 M8,15 H16"),
            [Icon.Clock] = Parse("M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M12,6 V12 L16,14"),
            [Icon.Pin] = Parse("M9,3 H15 L14,9 17,13 V15 H7 V13 L10,9 Z M12,15 V22"),
            [Icon.Apps] = Parse("M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z"),
            [Icon.Tools] = Parse("M15,3 A5,5 0 0 0 10,10 L3,17 7,21 14,14 A5,5 0 0 0 21,9 L17,10 14,7 Z"),
            [Icon.Network] = Parse("M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M3,12 H21 M12,3 C7,7 7,17 12,21 C17,17 17,7 12,3 Z"),
            [Icon.Power] = Parse("M12,3 V11 M7,5 A8.5,8.5 0 1 0 17,5"),
            [Icon.Info] = Parse("M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M12,11 V17 M12,7 V7.5"),
            [Icon.ArrowUp] = Parse("M12,20 V4 M6,10 L12,4 18,10"),
            [Icon.ArrowDown] = Parse("M12,4 V20 M6,14 L12,20 18,14"),
            [Icon.Folder] = Parse("M3,5 H10 L12,8 H21 V20 H3 Z"),
            [Icon.File] = Parse("M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19 M9,13 H16 M9,16 H16"),
            [Icon.Location] = Parse("M12,21 C10,18 5,13 5,9 A7,7 0 0 1 19,9 C19,13 14,18 12,21 Z M14.5,9 A2.5,2.5 0 1 1 9.5,9 A2.5,2.5 0 1 1 14.5,9")
        };

    internal static StreamGeometry Get(Icon icon) => Geometries[icon];

    internal static FrameworkElement Create(Icon icon, double size = 16, string brushKey = "Label.Primary",
        Control? foregroundSource = null)
    {
        var path = new Path
        {
            Data = Get(icon),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        if (foregroundSource is not null)
            path.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { Source = foregroundSource });
        else
            path.SetResourceReference(Shape.StrokeProperty, brushKey);
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }

    private static StreamGeometry Parse(string markup)
    {
        var geometry = (StreamGeometry)Geometry.Parse(markup);
        geometry.Freeze();
        return geometry;
    }
}
