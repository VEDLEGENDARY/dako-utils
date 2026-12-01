using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Dako.Controls;
using Windows.UI.Notifications.Management;
using static Dako.ShellStrings;

namespace Dako.NotificationCenter;

internal sealed record NotificationWidget(string Label, Action Open, Func<string?>? Describe = null,
    Func<FrameworkElement?>? Preview = null);

internal sealed class NotificationCenterView : Grid, IDisposable
{
    private readonly StackPanel notifications = new();
    private readonly NotificationCalendarView calendar;
    private readonly HashSet<string> expanded = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(TextBlock Text, Func<string?> Describe)> widgetStatus = [];
    private IDisposable? widgetJob;
    private IslandNotification[] items = [];
    private Action? stopWatching;
    private bool refreshing;
    private bool refreshAgain;
    private bool disposed;
    internal bool IsRequestingAccess { get; private set; }

    internal NotificationCenterView(Func<AppSettings> settings, IReadOnlyList<NotificationWidget> widgets,
        Action dateTimeSettings)
    {
        var body = new StackPanel { Margin = new Thickness(14) };
        body.Children.Add(Heading(Text("IslandNotifications")));
        body.Children.Add(notifications);
        body.Children.Add(Heading(Text("IslandCalendar")));
        calendar = new NotificationCalendarView(settings, dateTimeSettings);
        body.Children.Add(calendar);
        if (widgets.Count > 0)
        {
            body.Children.Add(Heading(Text("NotificationWidgets")));
            body.Children.Add(CreateWidgets(widgets));
        }
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.SetResourceReference(StyleProperty, "Surface.ScrollViewer");
        Children.Add(scroll);
        Loaded += Opened;
        Loaded += WidgetsLoaded;
        IsVisibleChanged += WidgetVisibilityChanged;
        Unloaded += WidgetsUnloaded;
    }

    private async void Opened(object sender, RoutedEventArgs args)
    {
        Loaded -= Opened;
        _ = calendar.LoadAsync();
        if (IslandNotifications.SupportsAccess())
            await RefreshAsync();
        else
            ShowStatus("IslandNotificationPackageRequired");
    }

    private async Task RefreshAsync(bool request = false)
    {
        if (disposed) return;
        if (refreshing)
        {
            refreshAgain = true;
            return;
        }
        refreshing = true;
        try
        {
            do
            {
                refreshAgain = false;
                IsRequestingAccess = request;
                var (access, current) = await IslandNotifications.ReadAsync(request, 40);
                IsRequestingAccess = false;
                request = false;
                if (disposed) return;
                switch (access)
                {
                    case UserNotificationListenerAccessStatus.Allowed:
                        TryWatch();
                        if (!items.SequenceEqual(current) || notifications.Children.Count == 0 || current.Length == 0)
                        {
                            items = current;
                            RenderNotifications();
                        }
                        break;
                    case UserNotificationListenerAccessStatus.Denied:
                        StopWatching();
                        items = [];
                        ShowStatus("IslandNotificationDenied", Text("OpenSettings"), OpenPrivacySettings);
                        break;
                    default:
                        StopWatching();
                        items = [];
                        ShowStatus("IslandNotificationPrompt", Text("IslandNotificationAllow"), () => _ = RefreshAsync(request: true));
                        break;
                }
            } while (refreshAgain);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
            if (!disposed)
            {
                StopWatching();
                items = [];
                ShowStatus("IslandNotificationUnavailable", Text("IslandCalendarRefresh"), () => _ = RefreshAsync());
            }
        }
        finally
        {
            IsRequestingAccess = false;
            refreshing = false;
        }
    }

    private void TryWatch()
    {
        if (stopWatching is not null) return;
        try
        {
            stopWatching = IslandNotifications.WatchChanges(() =>
            {
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(() => _ = RefreshAsync(), DispatcherPriority.Background);
            });
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            SettingsStore.Log(error);
        }
    }

    private void StopWatching()
    {
        try { stopWatching?.Invoke(); }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
        { SettingsStore.Log(error); }
        finally { stopWatching = null; }
    }

    private void RenderNotifications()
    {
        if (items.Length == 0)
        {
            ShowStatus("IslandNotificationEmpty");
            return;
        }
        notifications.Children.Clear();
        foreach (var group in items.GroupBy(item => string.IsNullOrWhiteSpace(item.AppId) ? item.App : item.AppId,
            StringComparer.OrdinalIgnoreCase))
        {
            var messages = group.ToArray();
            var body = new StackPanel();
            var name = Label(messages[0].App);
            name.FontWeight = FontWeights.SemiBold;
            name.Margin = new Thickness(0, 0, 0, 5);
            body.Children.Add(name);
            var entries = new StackPanel();
            body.Children.Add(entries);
            if (messages.Length > 3)
            {
                var toggle = new Button
                {
                    Style = OverlayHost.ShellStyle("ShellButton"), MinHeight = 28,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                toggle.Click += (_, _) =>
                {
                    if (!expanded.Remove(group.Key)) expanded.Add(group.Key);
                    Display();
                };
                body.Children.Add(toggle);
                Display();

                void Display()
                {
                    bool open = expanded.Contains(group.Key);
                    Populate(open ? messages.Length : 1);
                    toggle.Content = open ? Text("NotificationShowLess") : string.Format(Text("NotificationShowAll"), messages.Length);
                    AutomationProperties.SetItemStatus(toggle, Text(open ? "NotificationExpanded" : "NotificationCollapsed"));
                }
            }
            else
                Populate(messages.Length);
            notifications.Children.Add(new Card { Child = body, Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 6) });

            void Populate(int count)
            {
                entries.Children.Clear();
                foreach (var notification in messages.Take(count))
                    entries.Children.Add(NotificationRow(notification));
            }
        }
    }

    private FrameworkElement NotificationRow(IslandNotification notification)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 5) };
        string title = string.IsNullOrWhiteSpace(notification.Title) ? notification.App : notification.Title;
        var dismiss = Button("×", () => Dismiss(notification.Id));
        dismiss.Width = 30;
        dismiss.VerticalAlignment = VerticalAlignment.Top;
        dismiss.Margin = new Thickness(6, 0, 0, 0);
        dismiss.Padding = new Thickness(0);
        AutomationProperties.SetName(dismiss, string.Format(Text("NotificationDismiss"), title));
        DockPanel.SetDock(dismiss, Dock.Right);
        row.Children.Add(dismiss);
        var details = new StackPanel();
        details.Children.Add(Label(title));
        if (!string.IsNullOrWhiteSpace(notification.Body))
        {
            var text = Label(notification.Body, secondary: true);
            text.MaxHeight = 66;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.ToolTip = notification.Body;
            details.Children.Add(text);
        }
        details.Children.Add(Label(notification.Created.ToLocalTime().ToString("g"), secondary: true));
        row.Children.Add(details);
        return row;
    }

    private void Dismiss(uint id)
    {
        try
        {
            if (IslandNotifications.Dismiss(id))
            {
                items = items.Where(notification => notification.Id != id).ToArray();
                RenderNotifications();
            }
            _ = RefreshAsync();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
            items = [];
            ShowStatus("IslandNotificationUnavailable", Text("IslandCalendarRefresh"), () => _ = RefreshAsync());
        }
    }

    private void ShowStatus(string key, string? action = null, Action? invoke = null)
    {
        notifications.Children.Clear();
        var body = new StackPanel();
        var message = Label(Text(key), secondary: true);
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        body.Children.Add(message);
        if (action is not null && invoke is not null)
        {
            var button = Button(action, invoke);
            button.Margin = new Thickness(0, 7, 0, 0);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(button);
        }
        notifications.Children.Add(new Card { Child = body, Padding = new Thickness(10) });
    }

    private FrameworkElement CreateWidgets(IReadOnlyList<NotificationWidget> widgets)
    {
        var grid = new UniformGrid { Columns = 2 };
        foreach (var widget in widgets)
        {
            var content = new StackPanel();
            var title = Label(widget.Label);
            title.FontWeight = FontWeights.SemiBold;
            content.Children.Add(title);
            if (widget.Describe is { } describe)
            {
                var status = Label("", secondary: true);
                widgetStatus.Add((status, describe));
                content.Children.Add(status);
            }
            if (widget.Preview?.Invoke() is { } preview)
                content.Children.Add(preview);
            var open = Button(widget.Label, widget.Open);
            open.Content = content;
            open.HorizontalContentAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 0, 6, 6);
            open.MinHeight = 55;
            AutomationProperties.SetName(open, widget.Label);
            grid.Children.Add(open);
        }
        return grid;
    }

    private void UpdateWidgets()
    {
        foreach (var (label, describe) in widgetStatus)
        {
            string? value = describe();
            label.Visibility = string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
            if (label.Text != value) label.Text = value ?? "";
        }
    }

    private void WidgetsLoaded(object sender, RoutedEventArgs args) => SyncWidgetUpdates();
    private void WidgetVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => SyncWidgetUpdates();
    private void WidgetsUnloaded(object sender, RoutedEventArgs args) => StopWidgetUpdates();

    private void SyncWidgetUpdates()
    {
        if (disposed || !IsLoaded || !IsVisible || widgetStatus.Count == 0)
        {
            StopWidgetUpdates();
            return;
        }
        if (widgetJob is not null) return;
        UpdateWidgets();
        widgetJob = UiScheduler.Current.Every(Dispatcher, TimeSpan.FromSeconds(1), UpdateWidgets);
    }

    private void StopWidgetUpdates()
    {
        widgetJob?.Dispose();
        widgetJob = null;
    }

    private static void OpenPrivacySettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true })?.Dispose();

    private static TextBlock Heading(string text)
    {
        var label = Label(text);
        label.FontSize = 16;
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(0, 8, 0, 6);
        return label;
    }

    internal static TextBlock Label(string text, bool secondary = false)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = secondary ? 11 : 13 };
        label.SetResourceReference(TextBlock.ForegroundProperty, secondary ? "Label.Secondary" : "Label.Primary");
        return label;
    }

    internal static Button Button(string text, Action action)
    {
        var button = UtilityUi.Button(text, action);
        button.Style = OverlayHost.ShellStyle("ShellButton");
        button.MinHeight = 28;
        return button;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Loaded -= Opened;
        Loaded -= WidgetsLoaded;
        IsVisibleChanged -= WidgetVisibilityChanged;
        Unloaded -= WidgetsUnloaded;
        StopWidgetUpdates();
        StopWatching();
        calendar.Dispose();
    }
}
