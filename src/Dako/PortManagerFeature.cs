using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Icons;

namespace Dako;

internal sealed class PortManagerFeature : IOpenableFeature
{
    internal const string Id = "port-manager";
    private Window? overlay;

    public void Dispose() => overlay?.Close();

    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityPortManagerOpenPortManager"), Open);
    public void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeaturePorts"), 650, 430, Build, window => overlay = window);

    private static FrameworkElement Build(Window owner)
    {
        var root = new DockPanel { Margin = new Thickness(14) };
        var bar = new StackPanel();
        const string searchLabel = "Search by port, process, or protocol";
        bar.Children.Add(UtilityUi.Text(searchLabel));
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(search, searchLabel);
        bar.Children.Add(search);
        var line = new WrapPanel();
        bar.Children.Add(line);
        var protocol = new ComboBox { ItemsSource = new[] { "All protocols", "TCP", "UDP" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(protocol, "Port protocol");
        line.Children.Add(protocol);
        var family = new ComboBox { ItemsSource = new[] { "All addresses", "IPv4", "IPv6" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(family, "Address family");
        line.Children.Add(family);
        var sort = new ComboBox { ItemsSource = new[] { "Port order", "Process order", "Protocol order" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(sort, "Endpoint sort order");
        line.Children.Add(sort);
        var status = UtilityUi.Text(string.Empty);
        bar.Children.Add(status);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        var newlyOpened = new HashSet<(string Protocol, string Address, int Port, int Pid, DateTime? StartedUtc)>();
        var list = new RichList<ListeningPort, (string Protocol, string Address, int Port, int Pid, DateTime? StartedUtc)>(Key,
            port => new RichRow(port.Endpoint, Icon.Network, Thumbnail: WindowAppInfo.Icon(WindowAppInfo.Executable((uint)port.Pid)),
                Detail: $"{port.ProcessName} ({port.Pid})", Badge: $"{port.Protocol} · {ShellStrings.Text(port.Protocol == "TCP" ? "PortListening" : "PortBound")}",
                Pulse: newlyOpened.Remove(Key(port))));
        var style = new Style(typeof(ListBoxItem), list.ItemContainerStyle);
        style.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty,
            new System.Windows.Data.Binding(nameof(ListeningPort.Label))));
        list.ItemContainerStyle = style;
        root.Children.Add(list);
        IReadOnlyList<ListeningPort> ports = [];
        bool loading = false;
        bool loaded = false;
        static (string, string, int, int, DateTime?) Key(ListeningPort port) => (port.Protocol, port.Address, port.Port, port.Pid, port.StartedUtc);
        void Filter()
        {
            var matches = ports.Where(port => Matches(port, protocol.SelectedItem as string, search.Text.Trim()) && MatchesFamily(port, family.SelectedIndex));
            var results = (sort.SelectedIndex switch
            {
                1 => matches.OrderBy(port => port.ProcessName, StringComparer.CurrentCultureIgnoreCase).ThenBy(port => port.Port),
                2 => matches.OrderBy(port => port.Protocol, StringComparer.Ordinal).ThenBy(port => port.Port),
                _ => matches.OrderBy(port => port.Port)
            }).ToArray();
            list.Reconcile(results);
            status.Text = $"Showing {results.Length} of {ports.Count} endpoints";
        }
        async Task Refresh()
        {
            if (loading)
                return;
            loading = true;
            try
            {
                var previous = ports.Select(Key).ToHashSet();
                ports = await Task.Run(PortTable.Read);
                newlyOpened.Clear();
                if (loaded) newlyOpened.UnionWith(ports.Select(Key).Where(endpoint => !previous.Contains(endpoint)));
                loaded = true;
                Filter();
            }
            catch (Exception error) { status.Text = error.Message; }
            finally { loading = false; }
        }
        search.TextChanged += (_, _) => Filter();
        protocol.SelectionChanged += (_, _) => Filter();
        family.SelectionChanged += (_, _) => Filter();
        sort.SelectionChanged += (_, _) => Filter();
        owner.Loaded += (_, _) => _ = Refresh();
        line.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("IslandCalendarRefresh"), () => _ = Refresh()));
        line.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPortManagerCopyEndpoint"), () =>
        {
            if (list.SelectedItem is ListeningPort port)
                Clipboard.SetText(port.Endpoint);
        }));
        line.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPortManagerCopyPID"), () =>
        {
            if (list.SelectedItem is ListeningPort port)
                Clipboard.SetText(port.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }));
        line.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPortManagerCopyVisibleEndpoints"), () =>
        {
            if (list.Items.Count > 0)
                Clipboard.SetText(string.Join(Environment.NewLine, list.Items.Cast<ListeningPort>().Select(port => port.Label)));
        }));
        line.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPortManagerStopSelectedProcess"), async () =>
        {
            if (list.SelectedItem is not ListeningPort { Pid: > 4 } port || port.Pid == Environment.ProcessId)
                return;
            if (port.StartedUtc is not { } expectedStart)
                throw new InvalidOperationException("Windows did not provide the process identity. Refresh the list.");
            using var process = Process.GetProcessById(port.Pid);
            if (process.StartTime.ToUniversalTime() != expectedStart || !PortTable.Read().Contains(port))
                throw new InvalidOperationException("The port has changed. Refresh the list.");
            var hasWindow = process.MainWindowHandle != IntPtr.Zero;
            var message = string.Format(ShellStrings.Text(hasWindow ? "DialogRequestCloseProcess" : "DialogTerminateProcess"), port.ProcessName, port.Pid);
            if (!await DakoDialogs.Confirm(owner, message, Program.AppName))
                return;
            if (process.HasExited || process.StartTime.ToUniversalTime() != expectedStart || !PortTable.Read().Contains(port))
                throw new InvalidOperationException("The process no longer owns this port.");
            if (hasWindow)
            {
                if (!process.CloseMainWindow())
                {
                    status.Text = "The app did not accept the close request.";
                    return;
                }
            }
            else
                process.Kill();
            _ = Refresh();
        }));
        return root;
    }

    internal static bool Matches(ListeningPort port, string? protocol, string query) =>
        (protocol is not ("TCP" or "UDP") || port.Protocol == protocol)
        && port.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    internal static bool MatchesFamily(ListeningPort port, int family) =>
        family == 0 || port.Address.Contains(':') == (family == 2);
}
