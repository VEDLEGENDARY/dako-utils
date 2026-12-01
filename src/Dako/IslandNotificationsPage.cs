using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Windows.UI.Notifications.Management;

namespace Dako;

internal sealed class IslandNotificationsPage : IslandFeedPage
{
    private Action? unwatch;
    private Window? owner;
    private int eventQueued;

    internal IslandNotificationsPage() => Present(new("IslandNotificationPrompt", []));

    protected override IslandFeedContent Error => new("IslandNotificationUnavailable", [], "IslandCalendarRefresh", Refresh);

    protected override void OnActivated()
    {
        View.Loaded += AttachOwner;
        AttachOwner(View, new RoutedEventArgs());
    }

    private void AttachOwner(object sender, RoutedEventArgs args)
    {
        if (owner is not null || Window.GetWindow(View) is not { } window)
            return;
        owner = window;
        owner.Activated += RefreshAfterActivation;
    }

    protected override void OnDeactivated()
    {
        StopWatching();
        View.Loaded -= AttachOwner;
        if (owner is not null)
            owner.Activated -= RefreshAfterActivation;
        owner = null;
    }

    protected override async Task<IslandFeedContent> ReadAsync(bool requestAccess)
    {
        if (!IslandNotifications.SupportsAccess())
            return new("IslandNotificationPackageRequired", []);
        var (access, items) = await IslandNotifications.ReadAsync(requestAccess);
        return access switch
        {
            UserNotificationListenerAccessStatus.Allowed => new("IslandNotificationEmpty",
                items.Select(item => new IslandFeedRow(string.IsNullOrWhiteSpace(item.Title) ? item.App : item.Title,
                    string.IsNullOrWhiteSpace(item.Title) ? null : item.App)).ToArray()),
            UserNotificationListenerAccessStatus.Denied => new("IslandNotificationDenied", [], "OpenSettings",
                () => UtilityUi.ShellOpen("ms-settings:privacy-notifications")),
            _ => new("IslandNotificationPrompt", [], "IslandNotificationAllow", () => _ = RequestRefresh(requestAccess: true))
        };
    }

    protected override void AfterRead(IslandFeedContent content)
    {
        if (content.StatusKey != "IslandNotificationEmpty")
            StopWatching();
        else if (unwatch is null)
        {
            try { unwatch = IslandNotifications.WatchChanges(QueueRefresh); }
            catch (Exception error) { SettingsStore.Log(error); }
        }
    }

    private void StopWatching()
    {
        var stop = unwatch;
        unwatch = null;
        try { stop?.Invoke(); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    private void RefreshAfterActivation(object? sender, EventArgs args) => Refresh();
    private void Refresh() => _ = RequestRefresh();

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref eventQueued, 1) != 0)
            return;
        View.Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref eventQueued, 0);
            Refresh();
        }, DispatcherPriority.Background);
    }
}
