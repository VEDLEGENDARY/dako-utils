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
using Dako.Motion;
using Forms = System.Windows.Forms;

namespace Dako;

internal enum CaptureToolbarMode { Screen, Window, Area, RecordScreen, RecordArea }
internal enum CaptureDestination { Pictures, Desktop, Documents, Clipboard }

internal sealed record CaptureOptions(CaptureToolbarMode Mode = CaptureToolbarMode.Area, int Delay = 0,
    CaptureDestination Destination = CaptureDestination.Pictures, bool ShowPointer = false, bool Microphone = false,
    bool SystemAudio = true, bool ClickZoom = false, bool IncludeClickRipple = false);

internal static class CaptureToolbar
{
    internal static Window Create(Forms.Screen display, CaptureOptions initial, InputHookService? input,
        Action<Window, CaptureOptions> capture, Action moreTools)
    {
        const double width = 380, height = 44;
        var window = OverlayHost.Create(ShellStrings.Text("ScreenCapture"), true, width, height);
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
            IsDefault = true,
            MinWidth = 66,
            Height = 28,
            Style = OverlayHost.ShellStyle("ShellButton"),
            Padding = new Thickness(7, 0, 7, 0)
        };

        var modes = new SegmentedControl { Width = 155, Margin = new Thickness(0, 0, 5, 0) };
        var symbols = new[] { Icon.Display, Icon.Window, Icon.Region, Icon.Video, Icon.Record };
        var keys = new[] { "CaptureEntireScreen", "CaptureWindowMode", "CaptureSelectionMode", "CaptureRecordScreen", "CaptureRecordSelection" };
        for (int i = 0; i < symbols.Length; i++)
        {
            var glyph = new IconMorph { Symbol = symbols[i], Width = 18, Height = 18 };
            glyph.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
            var item = new ListBoxItem { Content = glyph, ToolTip = ShellStrings.Text(keys[i]) };
            AutomationProperties.SetName(item, (string)item.ToolTip);
            modes.Items.Add(item);
        }
        modes.SelectedIndex = (int)current.Mode;
        modes.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != modes || modes.SelectedIndex < 0) return;
            current = current with { Mode = (CaptureToolbarMode)modes.SelectedIndex };
            UpdateRun();
        };
        layout.Children.Add(modes);

        var options = new PopUpButton { Label = ShellStrings.Text("CaptureOptions"), MinWidth = 70, Margin = new Thickness(3, 0, 5, 0) };
        AutomationProperties.SetName(options, ShellStrings.Text("CaptureOptionsAutomation"));
        options.Click += (_, _) =>
        {
            if (menu.IsOpen) menu.Close();
            else menu.Show(options, Entries(), input, keyboard: !options.IsMouseOver);
        };
        layout.Children.Add(options);

        run.SetResourceReference(StateSurface.FillProperty, "Accent");
        run.SetResourceReference(StateSurface.InkProperty, "Accent.Text");
        run.Click += (_, _) => capture(window, current);
        layout.Children.Add(run);
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var label in new[] { "CaptureAction", "CaptureRecordAction" })
        {
            run.Content = ShellStrings.Text(label);
            run.Measure(unbounded);
            run.MinWidth = Math.Max(run.MinWidth, run.DesiredSize.Width);
        }
        UpdateRun();
        layout.Measure(unbounded);
        window.Width = Math.Max(width, layout.DesiredSize.Width + 12);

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

        void UpdateRun() => run.Content = current.Mode is CaptureToolbarMode.RecordArea or CaptureToolbarMode.RecordScreen
            ? ShellStrings.Text("CaptureRecordAction") : ShellStrings.Text("CaptureAction");

        IReadOnlyList<MenuEntry> Entries()
        {
            var entries = new List<MenuEntry>
            {
                new(ShellStrings.Text("CaptureSaveTo"), Submenu:
                [
                    Destination("CapturePicturesFolder", CaptureDestination.Pictures),
                    Destination("SettingsDesktop", CaptureDestination.Desktop),
                    Destination("SystemMenuDocuments", CaptureDestination.Documents),
                    Destination("CaptureClipboard", CaptureDestination.Clipboard)
                ]),
                new(ShellStrings.Text("IslandTimer"), Submenu:
                [
                    Delay(0), Delay(5), Delay(10)
                ]),
                new(ShellStrings.Text("CaptureShowPointer"), MenuKind.Check, Checked: current.ShowPointer,
                    Enabled: current.Mode is not (CaptureToolbarMode.RecordArea or CaptureToolbarMode.RecordScreen),
                    Invoke: () => current = current with { ShowPointer = !current.ShowPointer }),
                new(ShellStrings.Text("CaptureRecordMicrophone"), MenuKind.Check, Checked: current.Microphone,
                    Invoke: () => current = current with { Microphone = !current.Microphone }),
                new(ShellStrings.Text("CaptureRecordSystemAudio"), MenuKind.Check, Checked: current.SystemAudio,
                    Invoke: () => current = current with { SystemAudio = !current.SystemAudio })
            };
            if (input is not null)
                entries.Add(new(ShellStrings.Text("CaptureTrackClicks"), MenuKind.Check, Checked: current.ClickZoom,
                    Invoke: () => current = current with { ClickZoom = !current.ClickZoom }));
            if (input is not null)
                entries.Add(new(ShellStrings.Text("CaptureIncludeClickFeedback"), MenuKind.Check, Checked: current.IncludeClickRipple,
                    Invoke: () => current = current with { IncludeClickRipple = !current.IncludeClickRipple }));
            entries.Add(MenuEntry.Separator);
            entries.Add(new(ShellStrings.Text("CaptureMoreTools"), Invoke: moreTools));
            return entries;
        }

        MenuEntry Destination(string labelKey, CaptureDestination destination) => new(ShellStrings.Text(labelKey), MenuKind.Radio,
            Checked: current.Destination == destination, Invoke: () => current = current with { Destination = destination });
        MenuEntry Delay(int seconds) => new(seconds == 0 ? ShellStrings.Text("CaptureNoDelay") :
            string.Format(ShellStrings.Text("CaptureDelaySeconds"), seconds), MenuKind.Radio,
            Checked: current.Delay == seconds, Invoke: () => current = current with { Delay = seconds });
    }
}
