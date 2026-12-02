using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Controls;
using Dako.Motion;
using Screen = System.Windows.Forms.Screen;
using PixelRect = System.Drawing.Rectangle;

namespace Dako;

internal sealed class DisplayMap : Canvas
{
    private readonly Action<string> select;
    internal Action<string, int>? CommitBrightness { get; set; }
    private readonly SelectionPill selection = new();
    private readonly Dictionary<string, (Screen Screen, Border Plate, Slider Orb)> displays = new(StringComparer.OrdinalIgnoreCase);
    private string? active;

    internal DisplayMap(Action<string> select, Action<string, int>? setBrightness = null)
    {
        this.select = select;
        CommitBrightness = setBrightness;
        Height = 146;
        Margin = new Thickness(0, 4, 0, 8);
        ClipToBounds = true;
        selection.SetResourceReference(Border.BorderBrushProperty, "Selection.Stroke");
        selection.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        selection.BorderThickness = new Thickness(1);
        Children.Add(selection);
        SizeChanged += (_, _) => Layout();
        Loaded += (_, _) => Refresh();
    }

    internal void Refresh()
    {
        var current = Screen.AllScreens;
        var connected = current.Select(screen => screen.DeviceName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in displays.Keys.Where(key => !connected.Contains(key)).ToArray())
        {
            Children.Remove(displays[key].Plate);
            displays.Remove(key);
        }

        foreach (var screen in current)
        {
            if (displays.TryGetValue(screen.DeviceName, out var previous))
            {
                displays[screen.DeviceName] = (screen, previous.Plate, previous.Orb);
                continue;
            }
            string device = screen.DeviceName;
            var plate = new Border { BorderThickness = new Thickness(1) };
            plate.SetResourceReference(Border.BorderBrushProperty, "Separator");
            plate.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
            plate.SetResourceReference(Border.BackgroundProperty, "Fill.Control");
            var content = new StackPanel { Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
            var bounds = screen.Bounds;
            var name = new Button
            {
                Content = device + " · " + bounds.Width + " × " + bounds.Height,
                Style = ControlTheme.Get("SmallIconButtonStyle")
            };
            name.Click += (_, _) => Select(device);
            AutomationProperties.SetName(name, (string)name.Content);
            content.Children.Add(name);
            var orb = new ModuleSlider { Maximum = 100, Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(orb, ShellStrings.Text("DisplayMapBrightness") + " " + device);
            orb.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
                new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, e) =>
                {
                    if (!e.Canceled) CommitBrightness?.Invoke(device, (int)Math.Round(orb.Value));
                }));
            orb.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitBrightness?.Invoke(device, (int)Math.Round(orb.Value));
                    e.Handled = true;
                }
            };
            content.Children.Add(orb);
            plate.Child = content;
            plate.MouseLeftButtonUp += (_, _) => Select(device);
            Children.Add(plate);
            displays.Add(device, (screen, plate, orb));
        }
        SetZIndex(selection, 2);
        Layout();
    }

    private void Select(string device)
    {
        SetSelection(device);
        select(device);
    }

    internal void SetSelection(string? device)
    {
        active = device;
        MoveSelection();
    }

    internal void SetBrightness(string device, int level)
    {
        if (CommitBrightness is null || !displays.TryGetValue(device, out var display)) return;
        if (!display.Orb.IsMouseCaptureWithin) display.Orb.Value = level;
        display.Orb.Visibility = Visibility.Visible;
    }

    internal void Pulse()
    {
        if (active is not null && displays.TryGetValue(active, out var display)) MotionEffects.Enter(display.Plate);
    }

    private void Layout()
    {
        if (displays.Count == 0 || ActualWidth < 2 || ActualHeight < 2) return;
        var screens = displays.Values.Select(item => item.Screen.Bounds).ToArray();
        var extent = screens.Aggregate(PixelRect.Union);
        var available = new Size(Math.Max(1, ActualWidth - 8), Math.Max(1, ActualHeight - 8));
        foreach (var (screen, plate, _) in displays.Values)
        {
            var rect = Project(screen.Bounds, extent, available);
            SetLeft(plate, rect.X + 4);
            SetTop(plate, rect.Y + 4);
            plate.Width = Math.Max(1, rect.Width - 2);
            plate.Height = Math.Max(1, rect.Height - 2);
        }
        MoveSelection();
    }

    private void MoveSelection()
    {
        if (active is null || !displays.TryGetValue(active, out var display) || double.IsNaN(display.Plate.Width))
            selection.Move(Rect.Empty);
        else
            selection.Move(new Rect(GetLeft(display.Plate), GetTop(display.Plate), display.Plate.Width, display.Plate.Height),
                snap: !IsVisible || !IsLoaded);
    }

    internal static Rect Project(PixelRect screen, PixelRect extent, Size available)
    {
        if (extent.Width < 1 || extent.Height < 1) return Rect.Empty;
        double factor = Math.Min(available.Width / extent.Width, available.Height / extent.Height);
        return new Rect((screen.Left - (double)extent.Left) * factor + (available.Width - extent.Width * factor) / 2,
            (screen.Top - (double)extent.Top) * factor + (available.Height - extent.Height * factor) / 2,
            screen.Width * factor, screen.Height * factor);
    }
}
