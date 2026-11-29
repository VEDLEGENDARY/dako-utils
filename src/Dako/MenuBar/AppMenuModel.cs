using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dako.Material;
using Dako.Menus;
using Forms = System.Windows.Forms;

namespace Dako.MenuBar;

internal sealed class AppMenuModel : IDisposable
{
    private readonly Dictionary<IntPtr, HiddenWindow> hidden = [];
    private Window? undoToast;
    private sealed record HiddenWindow(uint Process, WindowService.WindowPlacement Placement);

    internal IReadOnlyList<MenuEntry> Build(IntPtr target, string name, IReadOnlyList<MenuEntry> native, AppSettings settings)
    {
        uint process = WindowService.ProcessId(target);
        bool Current() => process != 0 && WindowService.Foreground == target && WindowService.ProcessId(target) == process;
        var executable = WindowAppInfo.Executable(process);
        var version = ReadVersion(executable);
        List<MenuEntry> entries =
        [
            new($"About {name}", Enabled: version is not null, StillValid: Current, Invoke: () =>
                MessageBox.Show($"{version?.ProductName ?? name}\nVersion {version?.ProductVersion}", name))
        ];
        var preferences = HelpSearch.Flatten(native).FirstOrDefault(item =>
            item.Entry.Enabled && string.Equals(item.Entry.Shortcut?.Replace(" ", ""), "Ctrl+,", StringComparison.OrdinalIgnoreCase));
        if (preferences is not null)
            entries.Add(preferences.Entry with { Title = "Settings…" });
        entries.AddRange(
        [
            MenuEntry.Separator,
            new($"Hide {name}", StillValid: Current, Invoke: () => Hide(process, false, target)),
            new("Hide Others", StillValid: Current, Invoke: () => Hide(process, true, target)),
            new("Show All", Enabled: hidden.Count != 0, Invoke: () => Restore(hidden.Keys.ToArray())),
            MenuEntry.Separator,
            new($"Quit {name}", StillValid: Current, Invoke: () => Quit(target, process, name, executable, settings))
        ]);
        return entries;
    }

    internal static IReadOnlyList<MenuEntry> StandardView(IntPtr target) => Standard(
        target, [("Zoom In", "Ctrl++", 0xBB), ("Zoom Out", "Ctrl+−", 0xBD), ("Full Screen", "F11", 0x7A)]);

    internal static IReadOnlyList<MenuEntry> StandardEdit(IntPtr target) => Standard(
        target,
        [
            ("Undo", "Ctrl+Z", 0x5A), ("Redo", "Ctrl+Y", 0x59),
            ("Cut", "Ctrl+X", 0x58), ("Copy", "Ctrl+C", 0x43), ("Paste", "Ctrl+V", 0x56),
            ("Select All", "Ctrl+A", 0x41)
        ]);

    private static IReadOnlyList<MenuEntry> Standard(IntPtr target, (string Label, string Shortcut, ushort Key)[] commands)
    {
        uint process = WindowService.ProcessId(target);
        var result = new List<MenuEntry>(commands.Length + 2);
        foreach (var command in commands)
            result.Add(new(command.Label, Shortcut: command.Shortcut,
                Enabled: process != 0,
                StillValid: () => process != 0 && WindowService.Foreground == target && WindowService.ProcessId(target) == process,
                Invoke: () =>
                {
                    if (command.Key == 0x7A) InputInjection.KeyPress(command.Key);
                    else InputInjection.ControlKeyPress(command.Key);
                }));
        result.Add(MenuEntry.Separator);
        result.Add(new("Standard commands", MenuKind.Header));
        return result;
    }

    private void Hide(uint process, bool others, IntPtr target)
    {
        List<IntPtr> newlyHidden = [];
        foreach (var window in WindowService.Enumerate())
        {
            if ((window.ProcessId != process) != others ||
                !WindowService.TryGetPlacement(window.Handle, out var placement) || placement.ShowCommand == 2)
                continue;
            if (WindowService.Minimize(window.Handle))
            {
                hidden[window.Handle] = new(window.ProcessId, placement);
                newlyHidden.Add(window.Handle);
            }
        }
        if (others && newlyHidden.Count != 0)
            ShowUndo(target, () => Restore(newlyHidden));
    }

    private void Restore(IEnumerable<IntPtr> windows)
    {
        foreach (var window in windows)
            if (hidden.Remove(window, out var previous) && WindowService.ProcessId(window) == previous.Process &&
                WindowService.TryGetPlacement(window, out var current) && current.ShowCommand == 2)
                WindowService.Restore(window, previous.Placement);
    }

    private void ShowUndo(IntPtr target, Action undo)
    {
        undoToast?.Close();
        var toast = OverlayHost.Create("Windows hidden", false, 224, 54);
        undoToast = toast;
        GlassHost.Apply(toast, GlassKind.Acrylic);
        UtilityUi.ApplyTheme(toast.Resources);
        var button = UtilityUi.Button("Undo", () => { undo(); toast.Close(); });
        button.Focusable = false;
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var label = new TextBlock { Text = "Other apps hidden", VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        row.Children.Add(label);
        toast.Content = new GlassSurface { Padding = new Thickness(9, 4, 4, 4), Child = row };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => toast.Close();
        toast.Closed += (_, _) => { timer.Stop(); undoToast = null; };
        toast.WindowStartupLocation = WindowStartupLocation.Manual;
        OverlayHost.Position(toast, Forms.Screen.FromHandle(target).WorkingArea, top: false);
        toast.Show();
        timer.Start();
    }

    private static void Quit(IntPtr target, uint process, string name, string? executable, AppSettings settings)
    {
        if (executable is not null && settings.InstalledFeatures.Contains(QuitProtectionFeature.Id) &&
            (settings.ProtectedApps.Contains(executable, StringComparer.OrdinalIgnoreCase) ||
             settings.QuitProtectionAppModes.Keys.Contains(executable, StringComparer.OrdinalIgnoreCase)) &&
            MessageBox.Show($"Close all {name} windows?", Program.AppName, MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        if (WindowService.ProcessId(target) != process || !WindowService.IsApplicationWindow(target))
            return;
        foreach (var window in WindowService.Enumerate().Where(window => window.ProcessId == process))
            WindowService.Close(window.Handle);
    }

    private static FileVersionInfo? ReadVersion(string? path)
    {
        if (path is null) return null;
        try
        {
            var version = FileVersionInfo.GetVersionInfo(path);
            return string.IsNullOrWhiteSpace(version.ProductVersion) ? null : version;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose() => undoToast?.Close();
}
