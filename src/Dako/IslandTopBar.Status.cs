using System;
using Dako.Motion;
using Dako.Controls;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.ControlCenter;
using Dako.Material;
using Dako.MenuBar;
using Dako.NotificationCenter;
using Dako.Menus;
using Windows.Networking.Connectivity;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Rectangle = System.Drawing.Rectangle;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako;

internal sealed partial class IslandTopBar
{
    private void RefreshClock()
    {
        clockJob?.Dispose();
        clockJob = null;
        if (!window.IsVisible || !menuBar.IsVisible("clock"))
            return;
        var now = DateTimeOffset.Now;
        var time = menuBar.FormatClock(now.LocalDateTime, includeDate: false);
        var date = menuBar.FormatClock(now.LocalDateTime, includeDate: true);
        if (clock.Text != date)
        {
            if (TryFindResourceInk(dateButton) is { } ink) clock.Ink = compactClock.Ink = ink;
            clock.Update(date, countsDown: false);
            compactClock.Update(time, countsDown: false);
            AutomationProperties.SetName(dateButton, NotificationCenterTitle + ", " + date);
            AutomationProperties.SetName(timeButton, NotificationCenterTitle + ", " + date);
            timeButton.ToolTip = date;
        }
        var interval = menuBar.ClockSeconds ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute;
        var next = new DateTimeOffset(now.Ticks - now.Ticks % interval + interval, now.Offset);
        clockJob = UiScheduler.Current.At(window.Dispatcher, next, RefreshClock);
    }

    private static Brush? TryFindResourceInk(Button button) => button.Foreground ?? button.TryFindResource("Label.Primary") as Brush;

    private void TimeChanged(object? sender, EventArgs args) => window.Dispatcher.InvokeAsync(RefreshClock);
    private void PowerChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs args) => QueueStatus();
    private void NetworkChanged(object sender) => QueueStatus();

    private void QueueStatus() => window.Dispatcher.InvokeAsync(() =>
    {
        if (!window.IsVisible || statusQueued)
            return;
        statusQueued = true;
        window.Dispatcher.InvokeAsync(() =>
        {
            statusQueued = false;
            if (window.IsVisible)
                RefreshStatus();
        }, DispatcherPriority.Background);
    });

    private void RefreshStatus()
    {
        var power = Forms.SystemInformation.PowerStatus;
        var charge = power.BatteryChargeStatus;
        bool available = charge != Forms.BatteryChargeStatus.Unknown && !charge.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery);
        if (batteryAvailable != available)
        {
            batteryAvailable = available;
            ApplyStatusItems();
        }
        if (available)
        {
            var fraction = power.BatteryLifePercent;
            var charging = charge.HasFlag(Forms.BatteryChargeStatus.Charging);
            var description = string.Format(Text("TopBarBatteryCharge"), fraction.ToString("P0"));
            if (charging)
                description = string.Format(Text("TopBarCharging"), description);
            else if (power.PowerLineStatus == Forms.PowerLineStatus.Online)
                description = string.Format(Text("TopBarPluggedIn"), description);
            SetStatus(batteryButton, BatteryGlyph(fraction, charging), description);
        }

        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            var level = profile?.GetNetworkConnectivityLevel() ?? NetworkConnectivityLevel.None;
            var description = level switch
            {
                NetworkConnectivityLevel.InternetAccess => Text("TopBarInternet"),
                NetworkConnectivityLevel.ConstrainedInternetAccess => Text("TopBarLimitedInternet"),
                NetworkConnectivityLevel.LocalAccess => Text("TopBarLocalNetwork"),
                _ => Text("TopBarDisconnected")
            };
            var wifi = profile?.IsWlanConnectionProfile == true;
            var glyph = level == NetworkConnectivityLevel.None ? "\uE871" : wifi ? "\uE701" : "\uE839";
            SetStatus(networkButton, glyph, wifi && level != NetworkConnectivityLevel.None ? string.Format(Text("TopBarWifiStatus"), description) : description);
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            SetStatus(networkButton, "\uE871", Text("TopBarNetworkUnavailable"));
        }
    }

    internal static string BatteryGlyph(float fraction, bool charging)
    {
        int level = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 10);
        return (charging ? (char)(level >= 9 ? 0xE83E : 0xE85A + level) :
            (char)(level == 10 ? 0xE83F : 0xE850 + level)).ToString();
    }

    private static void SetStatus(Button button, string glyph, string description)
    {
        if (!Equals(button.Content, glyph))
            button.Content = glyph;
        if (!Equals(button.ToolTip, description))
        {
            button.ToolTip = description;
            AutomationProperties.SetName(button, description);
        }
    }
}
