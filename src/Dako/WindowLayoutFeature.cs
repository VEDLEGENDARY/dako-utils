using System;
using System.Collections.Generic;
using System.ComponentModel;
using Rectangle = System.Drawing.Rectangle;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Dako.Controls;
using Dako.Icons;
using Dako.Motion;
using static Dako.ShellStrings;
using Screen = System.Windows.Forms.Screen;

namespace Dako;

internal sealed class WindowLayoutFeature(HotkeyService hotkeys, Func<IntPtr> panelTarget,
    Func<AppSettings> readSettings, Action<AppSettings> save) : IFeature
{
    internal const string Id = "window-layout";
    private readonly List<IDisposable> shortcuts = [];
    private readonly Dictionary<IntPtr, WindowService.WindowPlacement> previous = new();
    private WindowEvents? windowEvents;
    private WindowEvents? moveEvents;
    private Rectangle beforeDrag;
    private readonly WindowTilingMotion motion = new();
    private Action<TimeSpan>? dragTick;
    private IntPtr draggedWindow;
    private WindowService.WindowPlacement dragPlacement;
    private const uint ControlAlt = 0x0003;

    private sealed record Tile(string Label, int Column, int Row, int Width, int Height, int Columns, int Rows, uint Key = 0)
    {
        internal Rectangle Within(Rectangle area) => Rectangle.FromLTRB(
            area.Left + area.Width * Column / Columns, area.Top + area.Height * Row / Rows,
            area.Left + area.Width * (Column + Width) / Columns, area.Top + area.Height * (Row + Height) / Rows);
    }

    private static readonly (string Group, Tile[] Tiles)[] Groups =
    [
        ("Halves", [new("Left Half",0,0,1,1,2,1,0x25), new("Right Half",1,0,1,1,2,1,0x27),
            new("Top Half",0,0,1,1,1,2,0x26), new("Bottom Half",0,1,1,1,1,2,0x28), new("Center Half",1,0,2,1,4,1)]),
        ("Thirds", [new("Left Third",0,0,1,1,3,1), new("Center Third",1,0,1,1,3,1), new("Right Third",2,0,1,1,3,1),
            new("Left Two Thirds",0,0,2,1,3,1), new("Right Two Thirds",1,0,2,1,3,1), new("Center Two Thirds",1,0,4,1,6,1),
            new("Top Third",0,0,1,1,1,3), new("Middle Third",0,1,1,1,1,3), new("Bottom Third",0,2,1,1,1,3),
            new("Top Two Thirds",0,0,1,2,1,3), new("Bottom Two Thirds",0,1,1,2,1,3)]),
        ("Quarter Rows", [new("Top Quarter",0,0,1,1,1,4), new("Upper Middle Quarter",0,1,1,1,1,4),
            new("Lower Middle Quarter",0,2,1,1,1,4), new("Bottom Quarter",0,3,1,1,1,4)]),
        ("Quarter Columns", [new("Left Quarter",0,0,1,1,4,1), new("Left Middle Quarter",1,0,1,1,4,1),
            new("Right Middle Quarter",2,0,1,1,4,1), new("Right Quarter",3,0,1,1,4,1)]),
        ("Sixths", [new("Top Left",0,0,1,1,3,2), new("Top Center",1,0,1,1,3,2), new("Top Right",2,0,1,1,3,2),
            new("Bottom Left",0,1,1,1,3,2), new("Bottom Center",1,1,1,1,3,2), new("Bottom Right",2,1,1,1,3,2)]),
        ("Corners", [new("Top Left",0,0,1,1,2,2), new("Top Right",1,0,1,1,2,2),
            new("Bottom Left",0,1,1,1,2,2), new("Bottom Right",1,1,1,1,2,2)])
    ];

    public void Start()
    {
        windowEvents = new(0x8001, 0x8001, (_, window) => previous.Remove(window));
        moveEvents = new(0x0A, 0x0B, OnMove);
        foreach (var tile in Groups.SelectMany(group => group.Tiles).Where(tile => tile.Key != 0))
            Register(tile, () => Apply(WindowService.Foreground, tile));
    }

    public void Dispose()
    {
        foreach (var shortcut in shortcuts)
            shortcut.Dispose();
        shortcuts.Clear();
        windowEvents?.Dispose();
        windowEvents = null;
        moveEvents?.Dispose();
        moveEvents = null;
        draggedWindow = IntPtr.Zero;
        EndPreview();
        motion.Dispose();
        previous.Clear();
    }

    private void Register(Tile tile, Action action)
    {
        try { shortcuts.Add(hotkeys.Register("layout." + tile.Key, Text("FeatureWindowLayout") + " · " + LayoutText(tile.Label), ControlAlt, tile.Key, action)); }
        catch (Win32Exception error) { SettingsStore.Log(error); }
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var content = new StackPanel();
            var status = UtilityUi.Text(string.Empty);
            content.Children.Add(new TextBlock
            {
                Text = Text("FeatureWindowLayout"), FontWeight = FontWeights.SemiBold,
                FontSize = 15
            });
            var edgeSnap = new Toggle
            {
                Content = Text("LayoutEdgeSnap"), IsChecked = readSettings().WindowEdgeSnap
            };
            edgeSnap.Click += (_, _) => save(readSettings() with { WindowEdgeSnap = edgeSnap.IsChecked == true });
            content.Children.Add(edgeSnap);
            var selector = new SegmentedControl
            {
                ItemsSource = Groups.Select(group => LayoutText(group.Group)).ToArray(),
                SelectedIndex = 0
            };
            content.Children.Add(selector);
            var layouts = new UniformGrid { Columns = 2 };
            content.Children.Add(layouts);
            void Populate()
            {
                if (selector.SelectedIndex < 0) return;
                layouts.Children.Clear();
                foreach (var tile in Groups[selector.SelectedIndex].Tiles)
                    AddButton(layouts, status, tile.Label, window => Apply(window, tile), tile.Key, tile);
            }
            selector.SelectionChanged += (_, _) => Populate();
            Populate();

            var other = AddGroup(content, "Other");
            AddButton(other, status, "Maximize", window => SavePosition(window, () => WindowService.Maximize(window)));
            AddButton(other, status, "Margin Maximize", window => Resize(window, area => Rectangle.Inflate(area, -16, -16)));
            AddButton(other, status, "Center", Center);
            AddButton(other, status, "Previous Display", window => MoveDisplay(window, -1));
            AddButton(other, status, "Next Display", window => MoveDisplay(window, 1));
            AddButton(other, status, "Restore", Restore);
            content.Children.Add(status);
            return content;
        }
    }

    private void OnMove(uint type, IntPtr window)
    {
        if (type == 0x0A)
        {
            draggedWindow = IntPtr.Zero;
            if (!readSettings().WindowEdgeSnap || !WindowService.IsApplicationWindow(window))
                return;
            draggedWindow = WindowService.TryGetPlacement(window, out dragPlacement) ? window : IntPtr.Zero;
            beforeDrag = WindowService.Bounds(window);
            if (draggedWindow != IntPtr.Zero && !WindowService.IsFullscreen(window) && Theme.Environment.Motion != MotionLevel.Off)
            {
                EndPreview();
                dragTick = _ => PreviewDrag();
                MotionClock.Current.Start(dragTick);
            }
            return;
        }

        var matchingDrag = draggedWindow == window;
        draggedWindow = IntPtr.Zero;
        EndPreview();
        if (!matchingDrag || !readSettings().WindowEdgeSnap || !WindowService.IsApplicationWindow(window)
            || WindowService.IsFullscreen(window))
            return;
        var frame = WindowService.Bounds(window);
        if (frame.IsEmpty || beforeDrag.IsEmpty || beforeDrag.Size != frame.Size || beforeDrag.Location == frame.Location)
            return;
        var (target, maximize) = SnapDestination(System.Windows.Forms.Cursor.Position);
        bool changed = maximize ? WindowService.Maximize(window) : !target.IsEmpty && motion.Place(window, target);
        if (changed) previous.TryAdd(window, dragPlacement);
    }

    private void PreviewDrag()
    {
        if (draggedWindow == IntPtr.Zero || !readSettings().WindowEdgeSnap ||
            Theme.Environment.Motion == MotionLevel.Off || !WindowService.IsApplicationWindow(draggedWindow))
        {
            EndPreview();
            return;
        }
        var pointer = System.Windows.Forms.Cursor.Position;
        var (target, _) = SnapDestination(pointer);
        motion.Outline(target, pointer);
    }

    private void EndPreview()
    {
        if (dragTick is not null) MotionClock.Current.Stop(dragTick);
        dragTick = null;
        motion.HideOutline();
    }

    private static (Rectangle Target, bool Maximize) SnapDestination(System.Drawing.Point pointer)
    {
        var screen = Screen.FromPoint(pointer);
        var display = screen.Bounds;
        const int threshold = 5;
        bool left = pointer.X <= display.Left + threshold;
        bool right = pointer.X >= display.Right - threshold;
        bool top = pointer.Y <= display.Top + threshold;
        bool bottom = pointer.Y >= display.Bottom - threshold;
        var tile = (left || right) && (top || bottom)
            ? Groups[5].Tiles[(bottom ? 2 : 0) + (right ? 1 : 0)]
            : left || right ? Groups[0].Tiles[right ? 1 : 0]
            : bottom ? Groups[0].Tiles[3] : null;
        return tile is not null ? (tile.Within(screen.WorkingArea), false)
            : top ? (screen.WorkingArea, true) : (Rectangle.Empty, false);
    }

    private static string LayoutText(string key) => Text("Layout" + key.Replace(" ", "", StringComparison.Ordinal));

    private static UniformGrid AddGroup(StackPanel content, string title)
    {
        content.Children.Add(new TextBlock
        {
            Text = LayoutText(title), Margin = new Thickness(0, 10, 0, 3)
        });
        var grid = new UniformGrid { Columns = 2 };
        content.Children.Add(grid);
        return grid;
    }

    private void AddButton(UniformGrid grid, TextBlock status, string text, Func<IntPtr, bool> action, uint key = 0, Tile? shape = null)
    {
        var title = LayoutText(text);
        var button = UtilityUi.Button(title, () => { });
        if (shape is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var tile = new Canvas { Width = 22, Height = 17, Margin = new Thickness(0, 0, 7, 0) };
            tile.SetResourceReference(Panel.BackgroundProperty, "Fill.Control");
            var place = shape.Within(new Rectangle(0, 0, 22, 17));
            var mark = new Border { Width = place.Width, Height = place.Height };
            mark.SetResourceReference(Border.BackgroundProperty, "Accent");
            Canvas.SetLeft(mark, place.X);
            Canvas.SetTop(mark, place.Y);
            tile.Children.Add(mark);
            row.Children.Add(tile);
            row.Children.Add(new TextBlock { Text = title });
            button.Content = row;
            System.Windows.Automation.AutomationProperties.SetName(button, title);
        }
        if (key != 0)
            button.ToolTip = hotkeys.Describe("layout." + key);
        button.Click += (_, _) =>
        {
            status.Text = action(panelTarget()) ? string.Empty : Text("LayoutUnavailable");
            if (status.Text.Length > 0)
                status.BringIntoView();
        };
        grid.Children.Add(button);
    }

    private bool Apply(IntPtr window, Tile tile) => Resize(window, tile.Within);

    private bool Resize(IntPtr window, Func<Rectangle, Rectangle> target) =>
        SavePosition(window, () => motion.Place(window, target(Screen.FromHandle(window).WorkingArea)));

    private bool SavePosition(IntPtr window, Func<bool> change)
    {
        if (!WindowService.TryGetPlacement(window, out var placement) || WindowService.IsFullscreen(window) || !change())
            return false;

        previous.TryAdd(window, placement);
        return true;
    }

    private bool Restore(IntPtr window) =>
        previous.TryGetValue(window, out var placement) && WindowService.Restore(window, placement) && previous.Remove(window);

    private bool Center(IntPtr window) => SavePosition(window, () => CenterWindow(window));

    internal static bool CenterWindow(IntPtr window)
    {
        if (!WindowService.IsApplicationWindow(window) || WindowService.IsFullscreen(window))
            return false;
        var bounds = WindowService.Bounds(window);
        var area = Screen.FromHandle(window).WorkingArea;
        var target = new Rectangle(area.Left + (area.Width - bounds.Width) / 2,
            area.Top + (area.Height - bounds.Height) / 2, bounds.Width, bounds.Height);
        return WindowService.Place(window, target, false);
    }

    internal static bool TileWindow(IntPtr window, int index) =>
        WindowService.IsApplicationWindow(window) && !WindowService.IsFullscreen(window) &&
        WindowService.Place(window, Groups[0].Tiles[index].Within(Screen.FromHandle(window).WorkingArea), true);

    private bool MoveDisplay(IntPtr window, int direction)
    {
        return SavePosition(window, () =>
        {
            var source = Screen.FromHandle(window);
            var displays = Screen.AllScreens.OrderBy(screen => screen.Bounds.Left).ThenBy(screen => screen.Bounds.Top).ToArray();
            if (displays.Length < 2)
                return false;
            var index = Array.FindIndex(displays, screen => screen.DeviceName == source.DeviceName);
            return index >= 0 && MoveWindow(window, displays[(index + direction + displays.Length) % displays.Length]);
        });
    }

    internal static bool MoveWindow(IntPtr window, Screen destination)
    {
        if (!WindowService.IsApplicationWindow(window) || WindowService.IsFullscreen(window))
            return false;
        var from = Screen.FromHandle(window).WorkingArea;
        var to = destination.WorkingArea;
        var bounds = WindowService.Bounds(window);
        var width = Math.Min(bounds.Width, to.Width);
        var height = Math.Min(bounds.Height, to.Height);
        var x = to.Left + Math.Clamp(bounds.Left - from.Left, 0, to.Width - width);
        var y = to.Top + Math.Clamp(bounds.Top - from.Top, 0, to.Height - height);
        return WindowService.Place(window, new(x, y, width, height), width != bounds.Width || height != bounds.Height);
    }
}
