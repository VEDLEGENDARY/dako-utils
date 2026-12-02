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
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;
using Dako.Controls;
using Windows.UI.Notifications.Management;
using static Dako.ShellStrings;

namespace Dako.NotificationCenter;

internal sealed record NotificationWidget(string Label, Action Open, Func<string?>? Describe = null,
    Func<FrameworkElement?>? Preview = null);

internal sealed class NotificationCenterView : Grid, IDisposable
{
    private readonly Button clear;
    private readonly StackPanel notifications = new();
    private readonly NotificationCalendarView calendar;
    private readonly Dictionary<string, NotificationGroup> groups = new(StringComparer.OrdinalIgnoreCase);
    private string? statusKey;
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
        var heading = new DockPanel();
        clear = Button(Text("NotificationClearAll"), Clear);
        DockPanel.SetDock(clear, Dock.Right);
        heading.Children.Add(clear);
        heading.Children.Add(Heading(Text("IslandNotifications")));
        body.Children.Add(heading);
        clear.IsEnabled = false;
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
                        if (!items.SequenceEqual(current) || notifications.Children.Count == 0 || statusKey is not null && statusKey != "IslandNotificationEmpty")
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
        clear.IsEnabled = items.Length > 0;
        if (items.Length == 0 && groups.Count == 0)
        {
            if (notifications.Children.Count == 0 || statusKey is not null) ShowStatus("IslandNotificationEmpty");
            return;
        }
        if (statusKey is not null)
        {
            statusKey = null;
            notifications.Children.Clear();
        }

        var current = items.GroupBy(item => string.IsNullOrWhiteSpace(item.AppId) ? item.App : item.AppId,
            StringComparer.OrdinalIgnoreCase).ToArray();
        var active = current.Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int entering = 0;
        for (int i = 0; i < current.Length; i++)
        {
            var group = current[i];
            if (!groups.TryGetValue(group.Key, out var view))
                groups.Add(group.Key, view = new NotificationGroup(this, group.Key, group.First().App));
            Place(notifications, view.Card, i);
            view.Update(group.ToArray(), ref entering);
        }

        int leaving = 0;
        foreach (var key in groups.Keys.Where(key => !active.Contains(key)).ToArray())
        {
            var card = groups[key].Card;
            groups.Remove(key);
            Exit(card, leaving++, () =>
            {
                notifications.Children.Remove(card);
                if (!disposed && items.Length == 0 && notifications.Children.Count == 0)
                    ShowStatus("IslandNotificationEmpty");
            });
        }
    }

    private void Clear()
    {
        try
        {
            items = items.Where(item => !IslandNotifications.Dismiss(item.Id)).ToArray();
            RenderNotifications();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
        }
        _ = RefreshAsync();
    }

    private static void Place(Panel panel, UIElement item, int index)
    {
        int before = panel.Children.IndexOf(item);
        if (before == index) return;
        if (before >= 0) panel.Children.RemoveAt(before);
        panel.Children.Insert(index, item);
    }

    private static void Enter(FrameworkElement item, int index)
    {
        MotionEffects.Enter(item, index);
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive) return;
        var slide = new TranslateTransform();
        item.RenderTransform = slide;
        MotionEffects.Apply(slide, TranslateTransform.YProperty, SpringAnimation.Bake(
            Tokens.Glide.Retarget(9, 0, 0), .05, 0, 12, delay: Tokens.Stagger(index)));
    }

    private static void Exit(FrameworkElement item, int index, Action remove)
    {
        if (!item.IsVisible || !item.IsLoaded || Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive)
        {
            remove();
            return;
        }
        item.IsHitTestVisible = false;
        item.ClipToBounds = true;
        var fade = Tokens.Fade(item.Opacity, 0);
        fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd;
        if (Theme.Environment.Motion == MotionLevel.Calm || item.ActualHeight <= 0)
        {
            fade.Completed += (_, _) => remove();
            MotionEffects.Apply(item, OpacityProperty, fade);
            return;
        }
        var delay = Tokens.Stagger(index);
        fade.BeginTime = delay;
        MotionEffects.Apply(item, OpacityProperty, fade);
        var collapse = SpringAnimation.Bake(Tokens.Settle.Retarget(item.ActualHeight, 0, 0),
            .1, 0, item.ActualHeight, delay: delay).Clone();
        collapse.Completed += (_, _) => remove();
        MotionEffects.Apply(item, HeightProperty, collapse);
    }

    private sealed class NotificationGroup
    {
        private readonly NotificationCenterView owner;
        private readonly string key;
        private readonly StackPanel entries = new();
        private readonly Button toggle;
        private readonly Dictionary<uint, NotificationRow> rows = new();
        private IslandNotification[] messages = [];
        internal Card Card { get; }

        internal NotificationGroup(NotificationCenterView owner, string key, string app)
        {
            this.owner = owner;
            this.key = key;
            var body = new StackPanel();
            var name = Label(app);
            name.FontWeight = FontWeights.SemiBold;
            name.Margin = new Thickness(0, 0, 0, 5);
            body.Children.Add(name);
            body.Children.Add(entries);
            toggle = new Button { Style = OverlayHost.ShellStyle("ShellButton"), MinHeight = 28,
                HorizontalAlignment = HorizontalAlignment.Left };
            toggle.Click += (_, _) =>
            {
                if (!owner.expanded.Remove(key)) owner.expanded.Add(key);
                int index = 0;
                Update(messages, ref index);
            };
            body.Children.Add(toggle);
            Card = new Card { Child = body, Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 6) };
        }

        internal void Update(IslandNotification[] next, ref int entering)
        {
            messages = next;
            bool open = owner.expanded.Contains(key);
            int count = next.Length > 3 && !open ? 1 : next.Length;
            var wanted = next.Take(count).Select(message => message.Id).ToHashSet();
            int leaving = 0;
            foreach (var id in rows.Keys.Where(id => !wanted.Contains(id)).ToArray())
            {
                var row = rows[id];
                rows.Remove(id);
                Exit(row, leaving++, () => entries.Children.Remove(row));
            }

            for (int i = 0; i < count; i++)
            {
                var message = next[i];
                bool added = !rows.TryGetValue(message.Id, out var row);
                if (added) rows.Add(message.Id, row = new NotificationRow(owner, message.Id));
                row!.Update(message);
                Place(entries, row, i);
                if (added) Enter(row, entering++);
            }
            toggle.Visibility = next.Length > 3 ? Visibility.Visible : Visibility.Collapsed;
            if (toggle.Visibility == Visibility.Visible)
            {
                toggle.Content = open ? Text("NotificationShowLess") : string.Format(Text("NotificationShowAll"), next.Length);
                AutomationProperties.SetItemStatus(toggle, Text(open ? "NotificationExpanded" : "NotificationCollapsed"));
            }
        }
    }

    private sealed class NotificationRow : DockPanel
    {
        private readonly TextBlock title = Label("");
        private readonly TextBlock body = Label("", secondary: true);
        private readonly TextBlock time = Label("", secondary: true);
        private readonly Button dismiss;
        private readonly TranslateTransform swipe = new();
        private IslandNotification? shown;

        internal NotificationRow(NotificationCenterView owner, uint id)
        {
            Margin = new Thickness(0, 3, 0, 5);
            dismiss = Button("×", () => owner.Dismiss(id));
            dismiss.Width = 30;
            dismiss.VerticalAlignment = VerticalAlignment.Top;
            dismiss.Margin = new Thickness(6, 0, 0, 0);
            dismiss.Padding = new Thickness(0);
            SetDock(dismiss, Dock.Right);
            Children.Add(dismiss);
            body.MaxHeight = 66;
            body.TextTrimming = TextTrimming.CharacterEllipsis;
            var details = new StackPanel { RenderTransform = swipe, IsManipulationEnabled = true };
            details.Children.Add(title);
            details.Children.Add(body);
            details.Children.Add(time);
            Children.Add(details);
            details.ManipulationStarting += (_, e) =>
            {
                MotionEffects.Apply(swipe, TranslateTransform.XProperty, null);
                e.ManipulationContainer = this;
                e.Mode = ManipulationModes.TranslateX;
            };
            details.ManipulationDelta += (_, e) =>
            {
                if (Theme.Environment.Motion == MotionLevel.Full) swipe.X = e.CumulativeManipulation.Translation.X;
            };
            details.ManipulationCompleted += (_, e) =>
            {
                double distance = Math.Abs(e.TotalManipulation.Translation.X);
                if (distance >= ActualWidth * .34 && distance > 0 || distance >= 28 && Math.Abs(e.FinalVelocities.LinearVelocity.X) > .65)
                {
                    owner.Dismiss(id);
                    return;
                }
                var from = swipe.X;
                swipe.X = 0;
                if (Theme.Environment.Motion == MotionLevel.Full)
                    MotionEffects.Apply(swipe, TranslateTransform.XProperty, SpringAnimation.Bake(Tokens.Glide, from, 0));
            };
        }

        internal void Update(IslandNotification message)
        {
            if (message == shown) return;
            shown = message;
            title.Text = string.IsNullOrWhiteSpace(message.Title) ? message.App : message.Title;
            body.Text = message.Body ?? "";
            body.ToolTip = message.Body;
            body.Visibility = string.IsNullOrWhiteSpace(message.Body) ? Visibility.Collapsed : Visibility.Visible;
            time.Text = message.Created.ToLocalTime().ToString("g");
            AutomationProperties.SetName(dismiss, string.Format(Text("NotificationDismiss"), title.Text));
        }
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
        if (statusKey == key && notifications.Children.Count == 1) return;
        statusKey = key;
        clear.IsEnabled = false;
        groups.Clear();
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
