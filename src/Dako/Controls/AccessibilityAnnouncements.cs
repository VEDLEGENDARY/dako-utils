using System;
using System.Windows;
using System.Windows.Automation.Peers;

namespace Dako.Controls;

internal static class AccessibilityAnnouncements
{
    internal static void Live(UIElement element)
    {
        if (element.IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal static void OnFirstRender(Window window, UIElement element)
    {
        window.ContentRendered += Announce;

        void Announce(object? sender, EventArgs args)
        {
            window.ContentRendered -= Announce;
            Live(element);
        }
    }
}
