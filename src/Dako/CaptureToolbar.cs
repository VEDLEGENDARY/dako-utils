using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Menus;
using Forms = System.Windows.Forms;

namespace Dako;

internal enum CaptureToolbarMode { Screen, Window, Area, RecordScreen, RecordArea }
internal enum CaptureDestination { Pictures, Desktop, Documents, Clipboard }

internal sealed record CaptureOptions(CaptureToolbarMode Mode = CaptureToolbarMode.Area, int Delay = 0,
    CaptureDestination Destination = CaptureDestination.Pictures, bool ShowPointer = false, bool Microphone = false,
    bool SystemAudio = true, bool ClickZoom = false);

internal static class CaptureToolbar
{
    internal static Window Create(Forms.Screen display, CaptureOptions initial, InputHookService? input,
        Action<Window, CaptureOptions> capture, Action moreTools)
    {
        const double width = 380, height = 44;
        var window = OverlayHost.Create("Screen Capture", true, width, height);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 22);
        OverlayHost.ExcludeFromCapture(window);
        var menu = new MenuHost();
        var current = initial;
        var layout = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center };
        var surface = new GlassSurface { CornerRadius = new CornerRadius(22), Child = layout };
        window.Content = surface;

        var run = new Button
        {
            Content = "Capture",
            IsDefault = true,
            Width = 66,
            Height = 28,
            Style = OverlayHost.ShellStyle("ShellButton"),
            Padding = new Thickness(0)
        };

        AddMode(CaptureToolbarMode.Screen, "Capture Entire Screen", Icon.Display);
        AddMode(CaptureToolbarMode.Window, "Capture Window", Icon.Window);
        AddMode(CaptureToolbarMode.Area, "Capture Selection", Icon.Region);
        AddSeparator();
        AddMode(CaptureToolbarMode.RecordScreen, "Record Entire Screen", Icon.Video);
        AddMode(CaptureToolbarMode.RecordArea, "Record Selection", Icon.Record);
        AddSeparator();

        var options = new PopUpButton { Label = "Options", Width = 70, Margin = new Thickness(3, 0, 5, 0) };
        AutomationProperties.SetName(options, "Capture options");
        options.Click += (_, _) =>
        {
            if (menu.IsOpen) menu.Close();
            else menu.Show(options, Entries(), input, keyboard: !options.IsMouseOver);
        };
        layout.Children.Add(options);

        run.SetResourceReference(Control.BackgroundProperty, "Accent");
        run.SetResourceReference(Control.ForegroundProperty, "Accent.Text");
        run.Click += (_, _) => capture(window, current);
        layout.Children.Add(run);
        UpdateRun();

        window.SourceInitialized += (_, _) => Place();
        window.DpiChanged += (_, _) => Place();
        window.Loaded += (_, _) =>
        {
            Place();
            run.Focus();
        };
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && !menu.IsOpen)
            {
                args.Handled = true;
                window.Close();
            }
        };
        window.Closed += (_, _) => menu.Dispose();
        return window;

        void Place() => OverlayHost.Position(window, display.WorkingArea, false,
            gap: (int)Math.Round(20 * VisualTreeHelper.GetDpi(window).DpiScaleY));

        void AddMode(CaptureToolbarMode mode, string label, Icon icon)
        {
            var regularGlyph = IconRegistry.Create(icon, 20);
            var selectedGlyph = IconRegistry.Create(icon, 20, "Selection.Text");
            var disabledGlyph = IconRegistry.Create(icon, 20, "Label.Disabled");
            var button = new RadioButton
            {
                GroupName = "CaptureMode",
                IsChecked = current.Mode == mode,
                Style = CaptureTheme.Style("CaptureModeStyle"),
                ToolTip = label
            };
            AutomationProperties.SetName(button, label);
            button.Checked += (_, _) =>
            {
                UpdateGlyph();
                current = current with { Mode = mode };
                UpdateRun();
            };
            button.Unchecked += (_, _) => UpdateGlyph();
            button.IsEnabledChanged += (_, _) => UpdateGlyph();
            UpdateGlyph();
            layout.Children.Add(button);

            void UpdateGlyph() => button.Content = !button.IsEnabled ? disabledGlyph :
                button.IsChecked == true ? selectedGlyph : regularGlyph;
        }

        void AddSeparator()
        {
            var separator = new Border { Width = 1, Height = 24, Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center };
            separator.SetResourceReference(Border.BackgroundProperty, "Separator");
            layout.Children.Add(separator);
        }

        void UpdateRun() => run.Content = current.Mode is CaptureToolbarMode.RecordArea or CaptureToolbarMode.RecordScreen
            ? "Record" : "Capture";

        IReadOnlyList<MenuEntry> Entries()
        {
            var entries = new List<MenuEntry>
            {
                new("Save To", Submenu:
                [
                    Destination("Pictures / Screenshots", CaptureDestination.Pictures),
                    Destination("Desktop", CaptureDestination.Desktop),
                    Destination("Documents", CaptureDestination.Documents),
                    Destination("Clipboard", CaptureDestination.Clipboard)
                ]),
                new("Timer", Submenu:
                [
                    Delay("None", 0), Delay("5 seconds", 5), Delay("10 seconds", 10)
                ]),
                new("Show Mouse Pointer", MenuKind.Check, Checked: current.ShowPointer,
                    Enabled: current.Mode is not (CaptureToolbarMode.RecordArea or CaptureToolbarMode.RecordScreen),
                    Invoke: () => current = current with { ShowPointer = !current.ShowPointer }),
                new("Record Microphone", MenuKind.Check, Checked: current.Microphone,
                    Invoke: () => current = current with { Microphone = !current.Microphone }),
                new("Record System Audio", MenuKind.Check, Checked: current.SystemAudio,
                    Invoke: () => current = current with { SystemAudio = !current.SystemAudio })
            };
            if (input is not null)
                entries.Add(new("Track Clicks for Zoom", MenuKind.Check, Checked: current.ClickZoom,
                    Invoke: () => current = current with { ClickZoom = !current.ClickZoom }));
            entries.Add(MenuEntry.Separator);
            entries.Add(new("More Capture Tools…", Invoke: moreTools));
            return entries;
        }

        MenuEntry Destination(string label, CaptureDestination destination) => new(label, MenuKind.Radio,
            Checked: current.Destination == destination, Invoke: () => current = current with { Destination = destination });
        MenuEntry Delay(string label, int seconds) => new(label, MenuKind.Radio,
            Checked: current.Delay == seconds, Invoke: () => current = current with { Delay = seconds });
    }
}

internal static class CaptureTheme
{
    private static ResourceDictionary? resources;

    internal static Style Style(string key)
    {
        resources ??= new() { Source = new Uri("/Dako;component/CaptureTheme.xaml", UriKind.Relative) };
        return (Style)resources[key];
    }
}
