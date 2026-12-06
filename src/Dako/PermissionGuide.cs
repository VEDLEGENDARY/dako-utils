using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Motion;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.UI.Notifications.Management;
using static Dako.ShellStrings;

namespace Dako;

internal static class PermissionGuide
{
    private static Window? current;
    private static Window? setup;
    internal static event Action? AccessChanged;

    internal static bool? Granted(Capability capability)
    {
        try
        {
            if (capability == Capability.Notifications && IslandNotifications.SupportsAccess())
                return UserNotificationListener.Current.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed;
            var key = capability switch { Capability.Camera => "webcam", Capability.Microphone => "microphone", _ => null };
            if (key is null) return null;
            var access = AppCapability.Create(key).CheckAccess();
            return access switch
            {
                AppCapabilityAccessStatus.Allowed => true,
                AppCapabilityAccessStatus.DeniedBySystem or AppCapabilityAccessStatus.DeniedByUser or AppCapabilityAccessStatus.UserPromptRequired => false,
                _ => null
            };
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static void SuppressDuringSetup(Window owner)
    {
        setup = owner;
        current?.Close();
        owner.Closed += (_, _) => { if (setup == owner) setup = null; };
    }

    internal static void Open(Capability capability, string uri)
    {
        UtilityUi.ShellOpen(uri);
        if (setup is null && capability is (Capability.Camera or Capability.Microphone or Capability.Notifications))
            Show(capability, () => Granted(capability));
        else current?.Close();
    }

    internal static Window Show(Capability capability, Func<bool?> granted,
        Func<TimeSpan, Action, IDisposable>? schedule = null)
    {
        current?.Close();
        var title = Text(capability.ToString());
        var window = OverlayHost.Create(title, false, 330, 145);
        schedule ??= (delay, action) => UiScheduler.Current.After(window.Dispatcher, delay, action);
        current = window;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SizeToContent = SizeToContent.Height;
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region);
        var flow = new StackPanel { Margin = new Thickness(12) };
        var heading = UtilityUi.Text(string.Format(Text("PermissionGuideTitle"), title), 16);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        flow.Children.Add(heading);
        var instructions = UtilityUi.Text(string.Join(System.Environment.NewLine, Text("PermissionGuideOpenPrivacy"),
            string.Format(Text("PermissionGuideAllow"), title), Text("PermissionGuideReturn")));
        AutomationProperties.SetLiveSetting(instructions, AutomationLiveSetting.Polite);
        flow.Children.Add(instructions);
        var mark = new IconMorph { Symbol = Icon.Info, Width = 18, Height = 18 };
        mark.SetResourceReference(IconMorph.InkProperty, "Accent");
        flow.Children.Add(mark);
        flow.Children.Add(UtilityUi.Button(Text("WindowCaptionClose"), window.Close));
        AutomationProperties.SetName(window, title);
        window.Content = new GlassSurface { Child = flow };
        AccessibilityAnnouncements.OnFirstRender(window, instructions);
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        window.Loaded += (_, _) => OverlayHost.Position(window, area, false, area.Right - 188, 38);
        IDisposable? poll = null, dismiss = null;
        bool confirmed = false;
        void Check()
        {
            poll = null;
            if (!window.IsVisible) return;
            if (granted() != true)
            {
                poll = schedule(TimeSpan.FromSeconds(1), Check);
                return;
            }
            confirmed = true;
            mark.Symbol = Icon.Check;
            instructions.Text = Text("PermissionGuideGranted");
            AccessibilityAnnouncements.Live(instructions);
            dismiss = schedule(Tokens.PanelFade.TimeSpan * 3, window.Close);
            AccessChanged?.Invoke();
        }
        window.IsVisibleChanged += (_, _) =>
        {
            if (window.IsVisible && !confirmed) poll ??= schedule(TimeSpan.FromSeconds(1), Check);
            else { poll?.Dispose(); poll = null; }
        };
        window.Closed += (_, _) =>
        {
            poll?.Dispose(); poll = null; dismiss?.Dispose();
            if (current == window) current = null;
        };
        window.Show();
        return window;
    }
}
