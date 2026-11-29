using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Menus;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako.ControlCenter;

internal sealed class PowerModeView
{
    private static readonly (Guid Id, string Label)[] Modes =
    [
        (new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), "ControlCenterPowerEfficiency"),
        (Guid.Empty, "ControlCenterPowerBalanced"),
        (new Guid("ded574b5-45a0-4f42-8737-46345c09c238"), "ControlCenterPowerPerformance")
    ];

    private readonly Action<string> open;
    private bool apiUnavailable = !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
    private (Forms.PowerLineStatus Source, Guid Mode)? confirmed;

    internal PowerModeView(Action<string> open)
    {
        this.open = open;
        Button.SetMenu(BuildMenu);
        AutomationProperties.SetName(Button, Text("ControlCenterPowerMode"));
        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);
        Status.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
    }

    internal PopUpButton Button { get; } = new() { Label = Text("ControlCenterPowerMode"), Margin = new Thickness(3) };

    internal TextBlock Status { get; } = new()
    {
        FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 2, 4, 4), Visibility = Visibility.Collapsed
    };

    internal void Refresh()
    {
        var current = Read();
        string detail = current is { } state
            ? FormatConfigured(state.Mode)
            : Text("ControlCenterPowerUnavailable");
        Button.ToolTip = detail;
        AutomationProperties.SetHelpText(Button, detail);
        if (confirmed.HasValue && !Nullable.Equals(confirmed, current))
        {
            confirmed = null;
            Status.Visibility = Visibility.Collapsed;
        }
    }

    private MenuEntry[] BuildMenu()
    {
        var settings = new MenuEntry(Text("ControlCenterPowerSettings"), Invoke: () => open("ms-settings:powersleep"));
        if (Read() is not { } current)
            return [new(Text("ControlCenterPowerUnavailable"), MenuKind.Header), settings];

        var title = Text(current.Source == Forms.PowerLineStatus.Online ? "ControlCenterPowerPluggedIn" : "ControlCenterPowerOnBattery");
        return
        [
            new(title, MenuKind.Header),
            .. Modes.Select(mode => new MenuEntry(Text(mode.Label), MenuKind.Radio, Checked: mode.Id == current.Mode,
                Invoke: () => Set(current.Source, mode.Id))),
            MenuEntry.Separator,
            settings
        ];
    }

    private (Forms.PowerLineStatus Source, Guid Mode)? Read()
    {
        if (apiUnavailable) return null;
        var source = Forms.SystemInformation.PowerStatus.PowerLineStatus;
        if (source == Forms.PowerLineStatus.Unknown) return null;
        try
        {
            Guid mode;
            uint result = source == Forms.PowerLineStatus.Online
                ? PowerGetUserConfiguredACPowerMode(out mode) : PowerGetUserConfiguredDCPowerMode(out mode);
            return result == 0 && Modes.Any(item => item.Id == mode) ? (source, mode) : null;
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            apiUnavailable = true;
            return null;
        }
    }

    private void Set(Forms.PowerLineStatus expectedSource, Guid mode)
    {
        confirmed = null;
        if (Forms.SystemInformation.PowerStatus.PowerLineStatus != expectedSource)
        {
            ShowStatus(Text("ControlCenterPowerSourceChanged"));
            return;
        }
        try
        {
            uint result = expectedSource == Forms.PowerLineStatus.Online
                ? PowerSetUserConfiguredACPowerMode(in mode) : PowerSetUserConfiguredDCPowerMode(in mode);
            if (result != 0)
            {
                SettingsStore.Log(new Win32Exception((int)result));
                ShowStatus(Text("ControlCenterPowerFailed"));
            }
            else if (Read() is { } current && current.Source == expectedSource && current.Mode == mode)
            {
                confirmed = current;
                ShowStatus(FormatConfigured(mode));
            }
            else
                ShowStatus(Text("ControlCenterPowerUnverified"));
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            SettingsStore.Log(error);
            apiUnavailable = true;
            ShowStatus(Text("ControlCenterPowerUnavailable"));
        }
        Refresh();
    }

    private static string FormatConfigured(Guid mode) =>
        string.Format(Text("ControlCenterConfiguredPowerMode"), Text(Modes.First(item => item.Id == mode).Label));

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.Visibility = Visibility.Visible;
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetUserConfiguredACPowerMode(out Guid mode);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetUserConfiguredDCPowerMode(out Guid mode);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerSetUserConfiguredACPowerMode(in Guid mode);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerSetUserConfiguredDCPowerMode(in Guid mode);
}
