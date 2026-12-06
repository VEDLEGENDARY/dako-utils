using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed partial class PackagesFeature : IOpenableFeature
{
    internal const string Id = "package-manager";
    private Window? overlay;
    private CancellationTokenSource? active;
    private TextBox? currentConsole;
    private Controls.TaskProgress? taskProgress;
    private string lastOutput = "";
    private bool queryRunning;

    public void Dispose()
    {
        active?.Cancel();
        overlay?.Close();
    }
    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityPackagesOpenAppUpdatesAndPackages"), Open);

    public void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeaturePackages"), 710, 460, Build, window => overlay = window);

    private FrameworkElement Build(Window owner)
    {
        var root = new DockPanel { Margin = new Thickness(14) };
        var header = new StackPanel();
        var input = new TextBox { ToolTip = "Search term or exact package ID", MaxLength = 150 };
        System.Windows.Automation.AutomationProperties.SetName(input, "Search term or exact package ID");
        header.Children.Add(input);
        var source = new ComboBox { ItemsSource = new[] { "All sources", "winget", "msstore" }, SelectedIndex = 0,
            Margin = new Thickness(0, 4, 0, 4) };
        System.Windows.Automation.AutomationProperties.SetName(source, "Package source");
        header.Children.Add(source);
        var buttons = new WrapPanel();
        header.Children.Add(buttons);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var console = new TextBox
        {
            Background = ThemeInk.Plate,
            IsReadOnly = true, AcceptsReturn = true, AcceptsTab = true, FontFamily = new("Consolas"), FontSize = 12,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(console, "Package command output");
        currentConsole = console;
        console.Text = lastOutput;
        root.Children.Add(console);

        Task Run(params string[] args) => Execute(WithSource(args, source.SelectedItem as string));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesCheckUpdates"), () => _ = Run("list", "--upgrade-available")));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesInstalledApps"), () => _ = Run("list")));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesListSources"), () => _ = Execute(["source", "list"])));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesSearchPackages"), () =>
        {
            var query = input.Text.Trim();
            if (query.Length > 0 && !query.StartsWith('-'))
                _ = Run("search", "--query", query);
        }));
        void ShowPackage(bool versions)
        {
            var id = input.Text.Trim();
            if (!PackageId().IsMatch(id))
            {
                console.Text = "Enter an exact package ID.";
                return;
            }
            _ = Run(versions ? ["show", "--id", id, "--exact", "--versions"] : ["show", "--id", id, "--exact"]);
        }
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesPackageDetails"), () => ShowPackage(false)));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesAvailableVersions"), () => ShowPackage(true)));
        foreach (var action in new[] { "install", "upgrade", "uninstall" })
        {
            buttons.Children.Add(UtilityUi.Button(char.ToUpperInvariant(action[0]) + action[1..], async () =>
            {
                var id = input.Text.Trim();
                if (!PackageId().IsMatch(id))
                {
                    console.Text = "Enter the exact package ID from the results.";
                    return;
                }
                if (action == "uninstall" && !await DakoDialogs.Confirm(owner, string.Format(ShellStrings.Text("DialogPackageUninstall"), id), Program.AppName))
                    return;
                _ = Run(action, "--id", id, "--exact");
            }));
        }
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesMicrosoftStoreUpdates"), () => UtilityUi.ShellOpen("ms-windows-store://downloadsandupdates")));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityPackagesCopyOutput"), () =>
        {
            if (!string.IsNullOrWhiteSpace(console.Text))
                Clipboard.SetText(console.Text);
        }));
        taskProgress = new Controls.TaskProgress(cancelKey: "UtilityPackagesCancelQuery");
        header.Children.Add(taskProgress);
        if (active is { } pending)
            taskProgress.Begin(ShellStrings.Text("TaskProgressPackages"), queryRunning ? pending.Cancel : null);
        owner.Closed += (_, _) =>
        {
            currentConsole = null;
            taskProgress = null;
            if (queryRunning)
                active?.Cancel();
        };
        return root;
    }

    internal static string[] WithSource(string[] arguments, string? source) =>
        source is "winget" or "msstore" ? [.. arguments, "--source", source] : arguments;

    private void SetOutput(string text)
    {
        lastOutput = text;
        if (currentConsole is not null)
            currentConsole.Text = text;
    }

    private async Task Execute(string[] arguments)
    {
        if (active is not null)
            return;
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        if (!File.Exists(winget))
        {
            SetOutput("WinGet is unavailable. Install or update App Installer from the Microsoft Store.");
            return;
        }

        using var operation = new CancellationTokenSource();
        active = operation;
        queryRunning = arguments[0] is "list" or "search" or "show" || arguments is ["source", "list"];
        taskProgress?.Begin(ShellStrings.Text("TaskProgressPackages"), queryRunning ? operation.Cancel : null);
        SetOutput(string.Empty);
        bool succeeded = false;
        try
        {
            var info = new ProcessStartInfo(winget)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            foreach (var argument in arguments.Append("--disable-interactivity"))
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("WinGet did not start.");
            var standard = ReadOutput(process.StandardOutput);
            var error = ReadOutput(process.StandardError);
            try { await process.WaitForExitAsync(queryRunning ? operation.Token : CancellationToken.None); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync();
                await Task.WhenAll(standard, error);
                SetOutput("WinGet query canceled.");
                return;
            }

            var result = (await standard).Trim() + Environment.NewLine + (await error).Trim();
            result = Ansi().Replace(result, "").Trim();
            if (result.Length > 70_000)
                result = result[..70_000];
            succeeded = process.ExitCode == 0;
            SetOutput(succeeded ? (result.Length == 0 ? "Done." : result)
                : $"{result}{Environment.NewLine}WinGet returned 0x{process.ExitCode:X8}. If setup or consent is required, run WinGet in Windows Terminal.");
        }
        catch (Exception error) { SetOutput(error.Message); }
        finally
        {
            active = null;
            queryRunning = false;
            if (succeeded) taskProgress?.Complete(ShellStrings.Text("TaskProgressComplete"));
            else taskProgress?.Reset();
        }
    }

    internal static async Task<string> ReadOutput(TextReader reader)
    {
        const int limit = 35_000;
        var output = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
        {
            var take = Math.Min(count, limit - output.Length);
            if (take > 0)
                output.Append(buffer, 0, take);
        }
        return output.ToString();
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,149}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageId();

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]", RegexOptions.CultureInvariant)]
    private static partial Regex Ansi();
}
