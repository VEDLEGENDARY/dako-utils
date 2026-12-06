using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed class QuitAppsFeature(HotkeyService hotkeys, Func<IntPtr> lastApp) : IOpenableFeature
{
    internal const string Id = "quit-apps";
    private Window? overlay;
    private IDisposable? shortcut;

    public void Start() => shortcut = hotkeys.Register("quit-apps.open", "Open Quit Apps", 3, 0x51, Open);

    public void Dispose()
    {
        overlay?.Close();
        shortcut?.Dispose();
        shortcut = null;
    }
    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityQuitAppsOpenQuitApps"), Open);

    public void Open()
    {
        var foreground = WindowService.Foreground;
        var keep = WindowService.IsApplicationWindow(foreground) ? foreground : lastApp();
        UtilityUi.Show(overlay, ShellStrings.Text("QuitAppsTitle"), 620, 415, window => Build(window, keep), value => overlay = value);
    }

    internal static FrameworkElement Build(Window window, IntPtr keep, Action? taskManager = null)
    {
        var keepProcess = WindowService.ProcessId(keep);
        var root = new DockPanel { Margin = new Thickness(14) };
        var header = UtilityUi.Text(ShellStrings.Text("QuitAppsTitle"), 17);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var search = new TextBox { ToolTip = "Search window titles", Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search window titles");
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);
        var status = UtilityUi.Text(Dako.ShellStrings.Text("UtilityQuitAppsAppsCanPromptYouTo"));
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        var controls = new WrapPanel();
        DockPanel.SetDock(controls, Dock.Bottom);
        root.Children.Add(controls);
        var list = new ListBox { SelectionMode = SelectionMode.Extended, DisplayMemberPath = nameof(DesktopWindow.Title) };
        root.Children.Add(list);

        System.Collections.Generic.IReadOnlyList<DesktopWindow> windows = [];
        void Filter()
        {
            var selected = list.SelectedItems.Cast<DesktopWindow>().Select(item => (item.Handle, item.ProcessId)).ToHashSet();
            var matches = windows.Where(item => MatchesTitle(item, search.Text.Trim())).ToArray();
            list.ItemsSource = matches;
            foreach (var item in matches.Where(item => selected.Contains((item.Handle, item.ProcessId))))
                list.SelectedItems.Add(item);
        }
        void Refresh()
        {
            windows = WindowService.Enumerate();
            Filter();
        }
        async void RequestClose(DesktopWindow[] requested)
        {
            if (requested.Length == 0)
                return;
            if (requested.Length > 1 && !await DakoDialogs.Confirm(window, string.Format(ShellStrings.Text("DialogCloseWindows"), requested.Length), Program.AppName))
                return;

            var open = WindowService.Enumerate().Select(item => (item.Handle, item.ProcessId)).ToHashSet();
            var sent = requested.Count(item => open.Contains((item.Handle, item.ProcessId)) && WindowService.Close(item.Handle));
            Refresh();
            status.Text = $"Sent {sent} of {requested.Length} close requests.";
        }

        controls.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityQuitAppsCloseSelected"), () => RequestClose(list.SelectedItems.Cast<DesktopWindow>().ToArray())));
        var all = UtilityUi.Button(Dako.ShellStrings.Text("UtilityQuitAppsCloseAllWindows"), () => RequestClose(windows.ToArray()));
        controls.Children.Add(all);
        var except = UtilityUi.Button(Dako.ShellStrings.Text("UtilityQuitAppsKeepFrontApp"), () => RequestClose(windows
            .Where(item => item.ProcessId != keepProcess).ToArray()));
        except.IsEnabled = keepProcess != 0;
        search.TextChanged += (_, _) =>
        {
            var unfiltered = string.IsNullOrWhiteSpace(search.Text);
            all.IsEnabled = unfiltered;
            except.IsEnabled = unfiltered && keepProcess != 0;
            Filter();
        };
        controls.Children.Add(except);
        controls.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("IslandCalendarRefresh"), Refresh));
        if (taskManager is not null)
            controls.Children.Add(UtilityUi.Button(ShellStrings.Text("TaskManagerMenu"), taskManager));
        Refresh();
        return root;
    }

    internal static bool MatchesTitle(DesktopWindow window, string query) =>
        window.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}
