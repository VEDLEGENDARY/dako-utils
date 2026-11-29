using System;
using System.Collections.Generic;
using System.ComponentModel;
using Rectangle = System.Drawing.Rectangle;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
        previous.Clear();
    }

    private void Register(Tile tile, Action action)
    {
        try { shortcuts.Add(hotkeys.Register("layout." + tile.Key, "Window Layout · " + tile.Label, ControlAlt, tile.Key, action)); }
        catch (Win32Exception error) { SettingsStore.Log(error); }
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var content = new StackPanel();
            var status = new TextBlock { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
            content.Children.Add(new TextBlock
            {
                Text = "Window Layout", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                FontSize = 15
            });
            var edgeSnap = new CheckBox
            {
                Content = "Snap at screen edges", IsChecked = readSettings().WindowEdgeSnap, Foreground = Brushes.White
            };
            edgeSnap.Click += (_, _) => save(readSettings() with { WindowEdgeSnap = edgeSnap.IsChecked == true });
            content.Children.Add(edgeSnap);
            foreach (var (group, tiles) in Groups)
            {
                var grid = AddGroup(content, group);
                foreach (var tile in tiles)
                    AddButton(grid, status, tile.Label, window => Apply(window, tile), tile.Key);
            }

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
            return;
        }

        var matchingDrag = draggedWindow == window;
        draggedWindow = IntPtr.Zero;
        if (!matchingDrag || !readSettings().WindowEdgeSnap || !WindowService.IsApplicationWindow(window)
            || WindowService.IsFullscreen(window))
            return;
        var frame = WindowService.Bounds(window);
        if (frame.IsEmpty || beforeDrag.IsEmpty || beforeDrag.Size != frame.Size || beforeDrag.Location == frame.Location)
            return;
        var pointer = System.Windows.Forms.Cursor.Position;
        var screen = Screen.FromPoint(pointer);
        var display = screen.Bounds;
        const int threshold = 5;
        var left = pointer.X <= display.Left + threshold;
        var right = pointer.X >= display.Right - threshold;
        var top = pointer.Y <= display.Top + threshold;
        var bottom = pointer.Y >= display.Bottom - threshold;
        var tile = (left || right) && (top || bottom)
            ? Groups[5].Tiles[(bottom ? 2 : 0) + (right ? 1 : 0)]
            : left || right ? Groups[0].Tiles[right ? 1 : 0]
            : bottom ? Groups[0].Tiles[3] : null;
        var changed = tile is not null ? WindowService.Place(window, tile.Within(screen.WorkingArea), true)
            : top && WindowService.Maximize(window);
        if (changed)
            previous.TryAdd(window, dragPlacement);
    }

    private static UniformGrid AddGroup(StackPanel content, string title)
    {
        content.Children.Add(new TextBlock
        {
            Text = title, Foreground = Brushes.White, Margin = new Thickness(0, 10, 0, 3)
        });
        var grid = new UniformGrid { Columns = 2 };
        content.Children.Add(grid);
        return grid;
    }

    private void AddButton(UniformGrid grid, TextBlock status, string text, Func<IntPtr, bool> action, uint key = 0)
    {
        var button = new Button { Content = text, Padding = new Thickness(4), Margin = new Thickness(0, 0, 4, 4) };
        if (key != 0)
            button.ToolTip = hotkeys.Describe("layout." + key);
        button.Click += (_, _) =>
        {
            status.Text = action(panelTarget()) ? string.Empty : "The selected action is unavailable for this window.";
            if (status.Text.Length > 0)
                status.BringIntoView();
        };
        grid.Children.Add(button);
    }

    private bool Apply(IntPtr window, Tile tile) => Resize(window, tile.Within);

    private bool Resize(IntPtr window, Func<Rectangle, Rectangle> target) =>
        SavePosition(window, () => WindowService.Place(window, target(Screen.FromHandle(window).WorkingArea), true));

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
