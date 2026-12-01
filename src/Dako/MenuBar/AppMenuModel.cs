using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Dako.Material;
using Dako.Menus;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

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
            new(string.Format(Text("TopBarAppAbout"), name), Enabled: version is not null, StillValid: Current, Invoke: () =>
                MessageBox.Show((version?.ProductName ?? name) + Environment.NewLine +
                    string.Format(Text("TopBarAppVersion"), version?.ProductVersion), name))
        ];
        var preferences = HelpSearch.Flatten(native).FirstOrDefault(item =>
            item.Entry.Enabled && string.Equals(item.Entry.Shortcut?.Replace(" ", ""), "Ctrl+,", StringComparison.OrdinalIgnoreCase));
        if (preferences is not null)
            entries.Add(preferences.Entry with { Title = Text("TopBarAppSettings") });
        entries.AddRange(
        [
            MenuEntry.Separator,
            new(string.Format(Text("TopBarAppHide"), name), StillValid: Current, Invoke: () => Hide(process, false, target)),
            new(Text("TopBarAppHideOthers"), StillValid: Current, Invoke: () => Hide(process, true, target)),
            new(Text("TopBarAppShowAll"), Enabled: hidden.Count != 0, Invoke: () => Restore(hidden.Keys.ToArray())),
            MenuEntry.Separator,
            new(string.Format(Text("TopBarAppQuit"), name), StillValid: Current, Invoke: () => Quit(target, process, name, executable, settings))
        ]);
        return entries;
    }

    internal static IReadOnlyList<MenuEntry> StandardView(IntPtr target) => Standard(
        target, [("TopBarAppZoomIn", "Ctrl++", 0xBB), ("TopBarAppZoomOut", "Ctrl+−", 0xBD), ("TopBarAppFullScreen", "F11", 0x7A)]);

    internal static IReadOnlyList<MenuEntry> StandardEdit(IntPtr target) => Standard(
        target,
        [
            ("TopBarAppUndo", "Ctrl+Z", 0x5A), ("TopBarAppRedo", "Ctrl+Y", 0x59),
            ("TopBarAppCut", "Ctrl+X", 0x58), ("Copy", "Ctrl+C", 0x43), ("TopBarAppPaste", "Ctrl+V", 0x56),
            ("TopBarAppSelectAll", "Ctrl+A", 0x41)
        ]);

    private static IReadOnlyList<MenuEntry> Standard(IntPtr target, (string Resource, string Shortcut, ushort Key)[] commands)
    {
        uint process = WindowService.ProcessId(target);
        var result = new List<MenuEntry>(commands.Length + 2);
        foreach (var command in commands)
            result.Add(new(Text(command.Resource), Shortcut: command.Shortcut,
                Enabled: process != 0,
                StillValid: () => process != 0 && WindowService.Foreground == target && WindowService.ProcessId(target) == process,
                Invoke: () =>
                {
                    if (command.Key == 0x7A) InputInjection.KeyPress(command.Key);
                    else InputInjection.ControlKeyPress(command.Key);
                }));
        result.Add(MenuEntry.Separator);
        result.Add(new(Text("TopBarAppStandardCommands"), MenuKind.Header));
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
        var toast = OverlayHost.Create(Text("TopBarAppWindowsHidden"), false, 224, 54);
        undoToast = toast;
        GlassHost.Apply(toast, GlassKind.Acrylic);
        UtilityUi.ApplyTheme(toast.Resources);
        var button = UtilityUi.Button(Text("TopBarAppUndo"), () => { undo(); toast.Close(); });
        button.Focusable = false;
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var label = new TextBlock { Text = Text("TopBarAppOtherAppsHidden"), TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        row.Children.Add(label);
        toast.Content = new GlassSurface { Padding = new Thickness(9, 4, 4, 4), Child = row };
        IDisposable? expiration = null;
        toast.Closed += (_, _) =>
        {
            expiration?.Dispose();
            if (ReferenceEquals(undoToast, toast)) undoToast = null;
        };
        toast.WindowStartupLocation = WindowStartupLocation.Manual;
        OverlayHost.Position(toast, Forms.Screen.FromHandle(target).WorkingArea, top: false);
        toast.Show();
        if (ReferenceEquals(undoToast, toast))
            expiration = UiScheduler.Current.At(toast.Dispatcher, DateTimeOffset.UtcNow.AddSeconds(4), toast.Close);
    }

    private static void Quit(IntPtr target, uint process, string name, string? executable, AppSettings settings)
    {
        if (executable is not null && settings.InstalledFeatures.Contains(QuitProtectionFeature.Id) &&
            (settings.ProtectedApps.Contains(executable, StringComparer.OrdinalIgnoreCase) ||
             settings.QuitProtectionAppModes.Keys.Contains(executable, StringComparer.OrdinalIgnoreCase)) &&
            MessageBox.Show(string.Format(Text("TopBarAppConfirmQuit"), name), Program.AppName, MessageBoxButton.YesNo,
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
