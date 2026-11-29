using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Dako;

internal sealed record IslandNotification(string App, string Title)
{
    internal uint Id { get; init; }
    internal string AppId { get; init; } = "";
    internal string Body { get; init; } = "";
    internal DateTimeOffset Created { get; init; }
}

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

    internal static async Task<(UserNotificationListenerAccessStatus Access, IslandNotification[] Items)> ReadAsync(
        bool request, int limit = 5)
    {
        var listener = UserNotificationListener.Current;
        var access = request ? await listener.RequestAccessAsync() : listener.GetAccessStatus();
        if (access != UserNotificationListenerAccessStatus.Allowed)
            return (access, []);

        var notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast);
        var items = notifications.OrderByDescending(item => item.CreationTime)
            .Take(limit)
            .Select(Describe)
            .OfType<IslandNotification>()
            .ToArray();
        return (access, items);
    }

    internal static bool Dismiss(uint id)
    {
        var listener = UserNotificationListener.Current;
        if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
            return false;
        listener.RemoveNotification(id);
        return true;
    }

    internal static Action WatchChanges(Action changed)
    {
        var listener = UserNotificationListener.Current;
        TypedEventHandler<UserNotificationListener, UserNotificationChangedEventArgs> handler = (_, _) => changed();
        listener.NotificationChanged += handler;
        return () => listener.NotificationChanged -= handler;
    }

    private static IslandNotification? Describe(UserNotification item)
    {
        try
        {
            var app = item.AppInfo;
            var lines = item.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?
                .GetTextElements().Select(element => element.Text).ToArray() ?? [];
            return new(app.DisplayInfo.DisplayName, lines.FirstOrDefault() ?? "")
            {
                Id = item.Id, AppId = app.AppUserModelId, Body = string.Join(" ", lines.Skip(1)), Created = item.CreationTime
            };
        }
        catch (Exception error) when (error is COMException or InvalidOperationException) { return null; }
    }
}
