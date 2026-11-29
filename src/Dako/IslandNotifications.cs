using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Dako;

internal sealed record IslandNotification(string App, string Title);

internal static class IslandNotifications
{
    internal static bool SupportsAccess()
    {
        try { return Package.Current is not null; }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    internal static async Task<(UserNotificationListenerAccessStatus Access, IslandNotification[] Items)> ReadAsync(bool request)
    {
        var listener = UserNotificationListener.Current;
        var access = request ? await listener.RequestAccessAsync() : listener.GetAccessStatus();
        if (access != UserNotificationListenerAccessStatus.Allowed)
            return (access, []);

        var notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast);
        var items = notifications.OrderByDescending(item => item.CreationTime)
            .Take(5)
            .Select(item => new IslandNotification(item.AppInfo.DisplayInfo.DisplayName,
                item.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().FirstOrDefault()?.Text ?? string.Empty))
            .ToArray();
        return (access, items);
    }
}
