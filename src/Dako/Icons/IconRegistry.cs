using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako.Icons;

public enum Icon
{
    Search, Close, Menu, ChevronRight, ChevronUpDown, Check, Wifi, Bluetooth, Hotspot,
    Sound, Mute, Brightness, Focus, Moon, Battery, Settings, Desktop, Keyboard, Display,
    Layout, Capture, Region, Window, Video, Record, Clipboard, Clock, Pin, Apps, Tools,
    Network, Power, Info, ArrowUp, ArrowDown, Folder, File, Location,
    Play, Pause, Stop, Sun, Coffee, Microphone, MicrophoneMuted, Music, Stopwatch,
    Gauge, Processor, Graphics, Charging, Drive, Plug, Home, Note, Command, Calendar, Sliders,
    SoundLow, BrightnessLow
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
            [Icon.SoundLow] = Parse("M3,9 H7 L12,5 V19 L7,15 H3 Z M16,9 Q19,12 16,15"),
            [Icon.Mute] = Parse("M3,9 H7 L12,5 V19 L7,15 H3 Z M16,10 Q18.5,12.5 21,15 M21,10 Q18.5,12.5 16,15"),
            [Icon.Brightness] = Parse("M12,3 V5 M12,19 V21 M3,12 H5 M19,12 H21 M5.6,5.6 L7,7 M17,17 L18.4,18.4 M5.6,18.4 L7,17 M17,7 L18.4,5.6 M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12"),
            [Icon.BrightnessLow] = Parse("M12,5 V7 M12,17 V19 M5,12 H7 M17,12 H19 M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12"),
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
            [Icon.Play] = Parse("M7,4 L7,20 13,16 13,8 Z M13,8 L13,16 19,12 19,12 Z"),
            [Icon.Pause] = Parse("M6,4 L6,20 10,20 10,4 Z M14,4 L14,20 18,20 18,4 Z"),
            [Icon.Stop] = Parse("M5,5 H19 V19 H5 Z"),
            [Icon.Sun] = Parse("M12,2 V5 M12,19 V22 M2,12 H5 M19,12 H22 M5,5 L7,7 M17,17 L19,19 M5,19 L7,17 M17,7 L19,5 M17,12 A5,5 0 1 1 7,12 A5,5 0 1 1 17,12"),
            [Icon.Coffee] = Parse("M4,6 H16 V14 Q16,18 10,18 Q4,18 4,14 Z M16,7 H18 A3,3 0 0 1 18,13 H16 M3,21 H20"),
            [Icon.Microphone] = Parse("M9,5 A3,3 0 0 1 15,5 V11 A3,3 0 0 1 9,11 Z M6,10 V11 A6,6 0 0 0 18,11 V10 M12,17 V22 M8,22 H16"),
            [Icon.MicrophoneMuted] = Parse("M9,5 A3,3 0 0 1 15,5 V11 A3,3 0 0 1 9,11 Z M6,10 V11 A6,6 0 0 0 18,11 V10 M12,17 V22 M8,22 H16 M3,3 L21,21"),
            [Icon.Music] = Parse("M9,18 V5 L20,3 V15 M9,18 A3,2 0 1 1 3,18 A3,2 0 1 1 9,18 M20,15 A3,2 0 1 1 14,15 A3,2 0 1 1 20,15 M9,9 L20,7"),
            [Icon.Stopwatch] = Parse("M20,14 A8,8 0 1 1 4,14 A8,8 0 1 1 20,14 M9,2 H15 M12,2 V6 M12,10 V14 L9,17 M17,7 L20,4"),
            [Icon.Gauge] = Parse("M4,19 A9,9 0 1 1 20,19 M12,5 V8 M5,12 H8 M16,12 H19 M12,15 L17,10"),
            [Icon.Processor] = Parse("M5,5 H19 V19 H5 Z M9,9 H15 V15 H9 Z M8,2 V5 M12,2 V5 M16,2 V5 M8,19 V22 M12,19 V22 M16,19 V22 M2,8 H5 M2,12 H5 M2,16 H5 M19,8 H22 M19,12 H22 M19,16 H22"),
            [Icon.Graphics] = Parse("M3,4 H21 V17 H3 Z M8,21 H16 M12,17 V21 M6,7 H10 V11 H6 Z M14,8 H18 M14,12 H18"),
            [Icon.Charging] = Parse("M3,7 H19 V17 H3 Z M22,10 V14 M12,8 L9,12 H14 L11,16"),
            [Icon.Drive] = Parse("M6,4 H18 L21,16 V20 H3 V16 Z M3,16 H21 M16,18 H18"),
            [Icon.Plug] = Parse("M8,3 V8 M16,3 V8 M6,8 H18 V11 Q18,17 12,17 Q6,17 6,11 Z M12,17 V22"),
            [Icon.Home] = Parse("M3,10 L12,3 21,10 V21 H3 Z M9,21 V14 H15 V21"),
            [Icon.Note] = Parse("M5,3 H19 V21 H5 Z M8,8 H16 M8,12 H16 M8,16 H13"),
            [Icon.Command] = Parse("M8,8 H16 V16 H8 Z M8,8 H5 A3,3 0 1 1 8,5 Z M16,8 V5 A3,3 0 1 1 19,8 Z M16,16 H19 A3,3 0 1 1 16,19 Z M8,16 V19 A3,3 0 1 1 5,16 Z"),
            [Icon.Calendar] = Parse("M4,5 H20 V21 H4 Z M8,3 V7 M16,3 V7 M4,10 H20 M8,14 H9 M12,14 H13 M16,14 H17 M8,17 H9 M12,17 H13"),
            [Icon.Sliders] = Parse("M6,3 V8 M6,12 V21 M12,3 V13 M12,17 V21 M18,3 V6 M18,10 V21 M4,8 H8 V12 H4 Z M10,13 H14 V17 H10 Z M16,6 H20 V10 H16 Z"),
            [Icon.Location] = Parse("M12,21 C10,18 5,13 5,9 A7,7 0 0 1 19,9 C19,13 14,18 12,21 Z M14.5,9 A2.5,2.5 0 1 1 9.5,9 A2.5,2.5 0 1 1 14.5,9")
        };

    internal static readonly Geometry DownloadArrowMark = Parse("M 8,3 L 8,12 M 4,8 L 8,12 12,8");
    internal static readonly Geometry DownloadCompleteMark = Parse("M 4,8 L 7,11 12,5");
    internal static readonly Geometry CalendarBackMark = Parse("M 8,1 L 3,6 8,11");
    internal static readonly Geometry CalendarForwardMark = Parse("M 4,1 L 9,6 4,11");
    internal static readonly Geometry CalendarExternalMark = Parse("M 4,3 L 1,3 1,11 9,11 9,8 M 6,1 L 11,1 11,6 M 11,1 L 5,7");
    internal static readonly Geometry PinFillMark = Parse("M 4,1 L 9,1 8,2 8,5 10,7 10,8 3,8 3,7 5,5 5,2 Z");
    internal static readonly Geometry PinStemMark = Parse("M 6.5,8 L 6.5,12");
    internal static readonly Geometry BrightnessChevronMark = Parse("M 1,3 L 5,7 9,3");
    internal static readonly Geometry TerminalMark = Parse("M2,4 L6,7 2,10 M8,10 H12");
    internal static readonly Geometry EditorCheckedMark = Parse("M 4,7.5 L 6.5,10 11,5");
    internal static readonly Geometry EditorPlusMark = Parse("M 4,7.5 L 11,7.5 M 7.5,4 L 7.5,11");
    internal static readonly Geometry EditorExternalMark = Parse("M 5,10 L 10,5 M 5,5 L 10,5 10,10");
    internal static readonly Geometry EditorMinusMark = Parse("M 4,7.5 L 11,7.5");
    internal static readonly Geometry SearchCloseMark = Parse("M 3.8,3.8 L 8.2,8.2 M 8.2,3.8 L 3.8,8.2");
    internal static readonly Geometry SearchHandleMark = Parse("M 7.4,7.4 L 11,11");
    internal static readonly Geometry SystemTilesMark = Parse("M0,0h6v6h-6z M8,0h6v6h-6z M0,8h6v6h-6z M8,8h6v6h-6z");
    internal static readonly Geometry ControlCenterMark = Parse("M4.5,2.25 H11.5 A2.25,2.25 0 0 1 11.5,6.75 H4.5 A2.25,2.25 0 0 1 4.5,2.25 Z M4.5,9.25 H11.5 A2.25,2.25 0 0 1 11.5,13.75 H4.5 A2.25,2.25 0 0 1 4.5,9.25 Z M4.5,4.5 H5.5 M10.5,11.5 H11.5");
    internal static readonly Geometry MonitorScaleMark = Parse("M 0,0.5 L 300,0.5");
    internal static readonly Geometry VolumeChevronMark = Parse("M 1,4 L 6,9 11,4");
    internal static readonly Geometry SpeakerFillMark = Parse("M 1,4 L 3,4 6,1 6,11 3,8 1,8 Z");
    internal static readonly Geometry MutedWavesMark = Parse("M 8,4 L 11,8 M 11,4 L 8,8");
    internal static readonly Geometry SpeakerWavesMark = Parse("M 8,3 Q 11,6 8,9 M 10,1 Q 15,6 10,11");
    internal static readonly Geometry ArtworkNoteMark = Parse("M 10,5 L 10,17 C 6,15 3,18 4,21 C 6,24 12,22 12,19 L 12,9 20,7 20,15 C 16,13 13,16 14,19 C 16,22 22,20 22,17 L 22,2 Z");
    internal static readonly Geometry TimerHandMark = Parse("M10,6 V11 L13,13 M8,1 H12");
    internal static readonly Geometry StopwatchHandMark = Parse("M10,6 V11 M8,1 H12 M15,4 L17,2");
    internal static readonly Geometry TimerPauseMark = Parse("M8,7 V13 M12,7 V13");
    internal static readonly Geometry TimerCheckMark = Parse("M6,10 L9,13 14,7");
    internal static readonly Geometry TransportPlay = Parse("M5,3 L21,12 5,21 Z");
    internal static readonly Geometry TransportPause = Parse("M5,3 L10,3 10,21 5,21 Z M14,3 L19,3 19,21 14,21 Z");
    internal static readonly Geometry TransportBack = Parse("M12,4 L1,12 12,20 Z M23,4 L12,12 23,20 Z");
    internal static readonly Geometry TransportNext = Parse("M1,4 L12,12 1,20 Z M12,4 L23,12 12,20 Z");

    internal static readonly Geometry SpeakerBody = Parse("M3,9 H7 L12,5 V19 L7,15 H3 Z");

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

    internal static Icon ForIsland(string symbol) => symbol switch
    {
        "awake" => Icon.Coffee,
        "microphone" => Icon.Microphone,
        "microphoneMuted" => Icon.MicrophoneMuted,
        "screenshot" => Icon.Capture,
        "recording" => Icon.Record,
        "stopRecording" => Icon.Stop,
        "music" => Icon.Music,
        "brightness" => Icon.Sun,
        "volume" => Icon.Sound,
        "pause" => Icon.Pause,
        "check" => Icon.Check,
        "timer" or "stopwatch" => Icon.Stopwatch,
        "speedTest" => Icon.Gauge,
        "cpu" or "memory" => Icon.Processor,
        "gpu" => Icon.Graphics,
        "battery" => Icon.Battery,
        "batteryExternal" => Icon.Charging,
        "network" => Icon.Network,
        "disk" => Icon.Drive,
        "power" => Icon.Plug,
        "panel" => Icon.Home,
        "note" => Icon.Note,
        "command" => Icon.Command,
        "calendar" => Icon.Calendar,
        _ => Icon.Sliders
    };

    internal static Image IslandImage(string symbol, Brush ink)
    {
        var pen = new Pen(ink, 1.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
        drawing.Children.Add(new GeometryDrawing(null, pen, Get(ForIsland(symbol))));
        if (drawing.CanFreeze) drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 17, Height = 17, IsHitTestVisible = false };
    }

    private static StreamGeometry Parse(string markup)
    {
        var geometry = (StreamGeometry)Geometry.Parse(markup);
        geometry.Freeze();
        return geometry;
    }
}
