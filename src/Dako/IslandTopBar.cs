using System;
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

internal sealed class IslandTopBar : IDisposable
{
    private const double Height = 28;
    private static readonly int AppBarMessage = RegisterWindowMessage("Dako.IslandTopBar.AppBar");
    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Window window;
    private readonly TextBlock clock;
    private readonly TextBlock compactClock;
    private readonly Button dateButton;
    private readonly Button timeButton;
    private readonly Button batteryButton;
    private readonly Button networkButton;
    private readonly TextBlock application;
    private readonly Button systemButton;
    private readonly Action? showSettings;
    private InputHookService? menuInput;
    private IDisposable? menuSubscription;
    private volatile WindowsMenuTap? menuTap;
    private readonly Button appMenuButton;
    private readonly Button windowMenuButton;
    private readonly Button helpMenuButton;
    private readonly Button explorerButton;
    private readonly Button overflowButton;
    private readonly Button controlCenterButton;
    private readonly ColumnDefinition notchSpace = new();
    private const double NotchClearance = 9;
    private readonly Grid layout;
    private readonly TopBarControlRow appSlot;
    private readonly TopBarControlRow statusSlot;
    private readonly Border barPlate;
    private readonly Dictionary<string, Button> statusButtons;
    private readonly List<(Button Button, Action Open)> menuTitles = [];
    private MenuBarPreferences menuBar = new();
    private AppSettings? configured;
    private Action<AppSettings>? saveSettings;
    private string? statusDrag;
    private bool batteryAvailable = true;
    private readonly Action? compactRoomChanged;
    private double previousCompactRoom = double.NaN;
    private readonly Action reposition;
    private Rectangle reserved;
    private bool registered;
    private bool positionQueued;
    private uint foregroundProcess;
    private IntPtr nativeMenuOwner;
    private NativeAppMenuItem[] nativeMenuGroups = [];
    private readonly UiaMenuProvider uiaMenuProvider = new();
    private IReadOnlyList<MenuEntry> uiaMenuRoots = [];
    private IntPtr uiaMenuOwner;
    private bool uiaLayoutDirty;
    private int uiaRequest;
    private readonly MenuHost menuHost = new();
    private readonly SystemMenuModel systemMenu = new();
    private readonly AppMenuModel appMenu = new();
    private readonly HelpSearch helpSearch = new();
    private readonly NotificationCenterHost notificationCenter = new();
    private Func<IReadOnlyList<NotificationWidget>>? notificationWidgets;
    private bool standardMenus;
    private Window? controlCenter;
    private Func<KeepAwakeFeature?>? keepAwake;
    private Func<CaptureFeature?>? capture;
    private Window? pendingControlCenterPlacement;
    private System.Drawing.Point? lastControlCenterPlacement;
    private IDisposable? foregroundWatch;
    private IDisposable? menuWatch;
    private IDisposable? clockJob;
    private bool statusQueued;

    internal IslandTopBar(Action? showSettings, Action reposition, Action? compactRoomChanged = null,
        Func<QuickToolsFeature?>? commandBar = null)
    {
        this.showSettings = showSettings;
        this.reposition = reposition;
        this.compactRoomChanged = compactRoomChanged;
        window = OverlayHost.Create(Text("TopBarTitle"), false, 600, Height);
        OverlayHost.ExcludeFromCapture(window);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.DpiChanged += (_, _) => QueuePosition();
        window.Closing += (_, _) => ReleaseReservation();
        window.SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(OnMessage);
            ApplyTopBarBackdrop();
        };

        layout = new Grid { Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent };
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(notchSpace);
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });

        systemButton = Button("", ShellStrings.Text("SystemMenu"), () => ToggleSystemMenu(false));
        var systemMark = new System.Windows.Shapes.Path { Width = 14, Height = 14,
            Data = Geometry.Parse("M0,0h6v6h-6z M8,0h6v6h-6z M0,8h6v6h-6z M8,8h6v6h-6z") };
        systemMark.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(Control.Foreground)) { Source = systemButton });
        systemButton.Content = systemMark;
        application = new TextBlock { Text = Text("TopBarDesktop"), FontSize = 13,
            FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        appMenuButton = Button("", Text("TopBarActiveApp"), OpenAppMenu);
        appMenuButton.Content = application;
        appMenuButton.MaxWidth = 180;
        appMenuButton.IsEnabled = false;
        windowMenuButton = Button(Text("TopBarWindow"), Text("TopBarWindowMenu"), OpenWindowMenu);
        helpMenuButton = Button(Text("TopBarHelp"), Text("TopBarHelpSearch"), OpenHelpSearch);
        windowMenuButton.IsEnabled = helpMenuButton.IsEnabled = false;
        explorerButton = Button(Text("TopBarFiles"), Text("TopBarOpenFiles"), () => Open("explorer.exe"));
        overflowButton = Button("…", ShellStrings.Text("TopBarMoreMenus"), ShowOverflow);
        overflowButton.SetResourceReference(FrameworkElement.MinWidthProperty, "Control.Standard");
        UIElement[] initialTitles = [systemButton, appMenuButton, windowMenuButton, helpMenuButton, explorerButton, overflowButton];
        appSlot = new TopBarControlRow(initialTitles, [systemButton, overflowButton, appMenuButton, windowMenuButton, helpMenuButton, explorerButton],
            alignRight: false, flexible: appMenuButton, minimumFlexibleWidth: 56);
        layout.Children.Add(appSlot);
        RegisterMenuTitle(systemButton, () => ToggleSystemMenu(false));
        RegisterMenuTitle(appMenuButton, OpenAppMenu);
        RegisterMenuTitle(windowMenuButton, OpenWindowMenu);
        RegisterMenuTitle(helpMenuButton, OpenHelpMenu);
        menuHost.SwitchMenu = SwitchBarMenu;

        batteryButton = Button("\uE83F", Text("TopBarPower"), () => Open("ms-settings:powersleep"), icon: true);
        networkButton = Button("\uE871", Text("TopBarNetworkSettings"), () => Open("ms-settings:network-status"), icon: true);
        var search = Button("\uE721", ShellStrings.Text("SearchAppsFiles"), () =>
        {
            if (commandBar?.Invoke() is { } command) command.Open();
            else if (!InputInjection.OpenSearch()) Open("search-ms:");
        }, icon: true);
        controlCenterButton = Button("", ShellStrings.Text("ControlCenterTitle"), ToggleControlCenter);
        var controlCenterIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M4.5,2.25 H11.5 A2.25,2.25 0 0 1 11.5,6.75 H4.5 A2.25,2.25 0 0 1 4.5,2.25 Z " +
                "M4.5,9.25 H11.5 A2.25,2.25 0 0 1 11.5,13.75 H4.5 A2.25,2.25 0 0 1 4.5,9.25 Z " +
                "M4.5,4.5 H5.5 M10.5,11.5 H11.5"),
            Width = 16, Height = 16, StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false
        };
        controlCenterIcon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new Binding(nameof(Control.Foreground)) { Source = controlCenterButton });
        controlCenterButton.Content = controlCenterIcon;
        controlCenterButton.IsVisibleChanged += (_, _) => QueueControlCenterPlacement();
        window.LocationChanged += (_, _) => QueueControlCenterPlacement();
        dateButton = Button("", NotificationCenterTitle, ToggleNotificationCenter);
        timeButton = Button("", NotificationCenterTitle, ToggleNotificationCenter);
        clock = new TextBlock();
        compactClock = new TextBlock();
        dateButton.Content = clock;
        timeButton.Content = compactClock;
        var volume = Button("\uE767", Text("ControlCenterSoundSettings"), () => Open("ms-settings:sound"), icon: true);
        statusButtons = new(StringComparer.Ordinal)
        {
            ["battery"] = batteryButton, ["network"] = networkButton, ["volume"] = volume,
            ["search"] = search, ["controls"] = controlCenterButton, ["clock"] = dateButton
        };
        foreach (var (id, button) in statusButtons)
            button.Tag = id;
        timeButton.Tag = "clock";
        foreach (var button in statusButtons.Values.Append(timeButton))
        {
            button.PreviewMouseLeftButtonDown += (_, args) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0) return;
                statusDrag = (string)button.Tag;
                args.Handled = true;
            };
            button.PreviewMouseLeftButtonUp += (_, args) =>
            {
                if (statusDrag is not { } source) return;
                statusDrag = null;
                args.Handled = true;
                ReorderStatus(source, (string)button.Tag);
            };
        }
        layout.MouseLeave += (_, _) => statusDrag = null;
        layout.PreviewMouseRightButtonUp += (_, args) =>
        {
            OpenStatusMenu(args.Source as Button ?? (FrameworkElement)layout);
            args.Handled = true;
        };
        statusSlot = new TopBarControlRow([], [], alignRight: true, alternatives: (dateButton, timeButton));
        ApplyStatusItems();
        Grid.SetColumn(statusSlot, 2);
        layout.Children.Add(statusSlot);
        barPlate = new Border { Child = layout };
        window.Content = barPlate;
        layout.LayoutUpdated += CompactLayoutUpdated;
        Theme.Environment.Changed += RefreshBackdrop;
    }

    internal void SetNotchWidth(double width)
    {
        var gap = new GridLength(Math.Ceiling(width) + 2 * NotchClearance);
        if (notchSpace.Width != gap)
            notchSpace.Width = gap;
    }

    private double FreeCenterHalf => layout.ActualWidth / 2 - NotchClearance -
        Math.Max(appSlot.PreferredWidth, statusSlot.PreferredWidth) - appSlot.RecoverySpace;

    internal double CompactSideRoom(double restingWidth) => Math.Max(0, Math.Floor(FreeCenterHalf - restingWidth / 2));

    private void CompactLayoutUpdated(object? sender, EventArgs args)
    {
        double room = Math.Floor(FreeCenterHalf);
        if (!window.IsVisible || room == previousCompactRoom)
            return;
        previousCompactRoom = room;
        compactRoomChanged?.Invoke();
    }

    internal Rectangle ShowAt(Rectangle display, Rectangle workingArea)
    {
        IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
        var hwnd = new HWND(handle);
        uint previousDpi = PInvoke.GetDpiForWindow(hwnd);
        var area = Move(previousDpi);
        uint currentDpi = PInvoke.GetDpiForWindow(hwnd);
        if (currentDpi != 0 && currentDpi != previousDpi)
            area = Move(currentDpi);
        if (!window.IsVisible)
        {
            window.Show();
            foregroundWatch = WindowCatalog.WatchForeground(RefreshForeground);
            menuWatch = new WindowEvents(7, 7, (_, _) => RefreshForeground(WindowService.Foreground),
                windowObjectsOnly: false, reportError: SettingsStore.Log);
            Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
            Microsoft.Win32.SystemEvents.TimeChanged += TimeChanged;
            NetworkInformation.NetworkStatusChanged += NetworkChanged;
            RefreshForeground(WindowService.Foreground);
            RefreshStatus();
            RefreshClock();
        }
        // Use the visible HWND as the anchor after WPF and the shell have applied placement.
        return GetWindowRect(handle, out var placed) && placed.Rectangle is { Width: > 0, Height: > 0 } bounds
            ? bounds : area;

        Rectangle Move(uint dpi)
        {
            int height = (int)Math.Round(window.Height * (dpi == 0 ? 1 : dpi / 96d));
            var area = Reserve(handle, display, height) ?? new Rectangle(workingArea.Location,
                new System.Drawing.Size(workingArea.Width, height));
            if (GetWindowRect(handle, out var actual) && actual.Rectangle == area)
                return area;
            PInvoke.SetWindowPos(hwnd, new HWND(new IntPtr(-1)), area.Left, area.Top, area.Width, area.Height,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            return area;
        }
    }

    private Rectangle? Reserve(IntPtr handle, Rectangle display, int height)
    {
        var data = new AppBarData(handle);
        if (!registered)
        {
            data.Callback = (uint)AppBarMessage;
            registered = AppBarMessage != 0 && SHAppBarMessage(0, ref data) != 0;
            if (!registered)
                return null;
        }
        data.Edge = 1; // ABE_TOP
        data.Bounds = new NativeRect(display.Left, display.Top, display.Right, display.Bottom);
        if (SHAppBarMessage(2, ref data) == 0)
            return null;
        data.Bounds.Bottom = data.Bounds.Top + height;
        if (data.Bounds.Rectangle == reserved)
            return reserved;
        if (SHAppBarMessage(3, ref data) == 0)
            return null;
        reserved = data.Bounds.Rectangle;
        return reserved;
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == TaskbarCreated && TaskbarCreated != 0)
        {
            registered = false;
            reserved = Rectangle.Empty;
            QueuePosition();
        }
        else if (message == AppBarMessage && registered && wParam == (IntPtr)1)
            QueuePosition();
        else if (registered && message is 0x0006 or 0x0047)
        {
            var data = new AppBarData(hwnd);
            SHAppBarMessage(message == 0x0006 ? 6u : 9u, ref data);
        }
        return IntPtr.Zero;
    }

    private void QueuePosition()
    {
        if (positionQueued)
            return;
        positionQueued = true;
        _ = window.Dispatcher.BeginInvoke(() =>
        {
            positionQueued = false;
            if (window.IsVisible)
                reposition();
        });
    }

    internal void Hide()
    {
        StopWatching();
        InvalidateUiaMenus();
        menuHost.Close();
        helpSearch.Close();
        notificationCenter.Close();
        SetMenuInput(null);
        controlCenter?.Close();
        window.Hide();
        ReleaseReservation();
    }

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
            clock.Text = date;
            compactClock.Text = time;
            AutomationProperties.SetName(dateButton, NotificationCenterTitle + ", " + date);
            AutomationProperties.SetName(timeButton, NotificationCenterTitle + ", " + date);
            timeButton.ToolTip = date;
        }
        var interval = menuBar.ClockSeconds ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute;
        var next = new DateTimeOffset(now.Ticks - now.Ticks % interval + interval, now.Offset);
        clockJob = UiScheduler.Current.At(window.Dispatcher, next, RefreshClock);
    }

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

    private void StopWatching()
    {
        if (foregroundWatch is null)
            return;
        foregroundWatch.Dispose();
        foregroundWatch = null;
        menuWatch?.Dispose();
        menuWatch = null;
        clockJob?.Dispose();
        clockJob = null;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
        Microsoft.Win32.SystemEvents.TimeChanged -= TimeChanged;
        NetworkInformation.NetworkStatusChanged -= NetworkChanged;
    }

    private void RefreshForeground(IntPtr foreground)
    {
        if (menuHost.IsOpen || helpSearch.IsOpen || notificationCenter.IsOpen)
            return;
        uint processId = WindowService.IsApplicationWindow(foreground) ? WindowService.ProcessId(foreground) : 0;
        RefreshNativeMenus(processId == 0 ? IntPtr.Zero : foreground);
        appMenuButton.IsEnabled = processId != 0;
        if (processId == foregroundProcess)
            return;
        foregroundProcess = processId;
        string title = Text("TopBarDesktop");
        if (processId != 0)
        {
            try
            {
                using var process = Process.GetProcessById((int)processId);
                title = process.ProcessName;
                if (process.MainModule?.FileVersionInfo.FileDescription is { Length: > 0 } description)
                    title = description;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        application.Text = title;
        AutomationProperties.SetName(appMenuButton, string.Format(Text("TopBarMenuForApp"), title));
    }

    internal void Configure(AppSettings settings, Action<AppSettings> save,
        Func<KeepAwakeFeature?>? keepAwake = null, Func<CaptureFeature?>? capture = null,
        Func<IReadOnlyList<NotificationWidget>>? notificationWidgets = null)
    {
        this.keepAwake = keepAwake;
        this.capture = capture;
        this.notificationWidgets = notificationWidgets;
        saveSettings = save;
        configured = settings;
        var preferences = settings.MenuBar ?? new();
        if (menuBar == preferences) return;
        bool materialChanged = menuBar.Solid != preferences.Solid;
        menuBar = preferences;
        RefreshClock();
        window.Height = menuBar.Compact ? 24 : Height;
        if (materialChanged && window.IsLoaded)
            ApplyTopBarBackdrop();
        ApplyStatusItems();
    }

    private void ApplyStatusItems()
    {
        var ordered = menuBar.OrderedItems().SelectMany(id =>
            id == "clock" ? new[] { dateButton, timeButton } : [statusButtons[id]]).ToArray();
        foreach (var button in ordered)
        {
            var id = (string)button.Tag;
            button.Visibility = menuBar.IsVisible(id) && (id != "battery" || batteryAvailable)
                ? Visibility.Visible : Visibility.Collapsed;
        }
        statusSlot.SetItems(ordered, ordered);
    }

    private void SaveMenuBar(MenuBarPreferences preferences)
    {
        if (configured is not { } settings || saveSettings is not { } save)
            return;
        save(settings with { MenuBar = preferences });
    }

    private void ClearRecentItems()
    {
        if (configured is { } settings)
            saveSettings?.Invoke(settings with { RecentItemsClearedAt = DateTimeOffset.UtcNow });
    }

    private void ReorderStatus(string source, string target)
    {
        if (source == target) return;
        var order = menuBar.OrderedItems().ToList();
        int destination = order.IndexOf(target);
        order.Remove(source);
        order.Insert(destination, source);
        SaveMenuBar(menuBar with { Order = order.ToArray() });
    }

    private void OpenStatusMenu(FrameworkElement anchor)
    {
        notificationCenter.Close();
        var entries = menuBar.OrderedItems().Select(id => new MenuEntry(id switch
        {
            "battery" => Text("TopBarBattery"),
            "network" => Text("IslandNetwork"),
            "volume" => Text("TopBarVolume"),
            "search" => Text("TopBarSearch"),
            "controls" => Text("ControlCenterTitle"),
            _ => Text("TopBarClock")
        }, MenuKind.Check, Checked: menuBar.IsVisible(id), Invoke: () =>
        {
            var hidden = (menuBar.Hidden ?? []).ToHashSet(StringComparer.Ordinal);
            if (!hidden.Remove(id)) hidden.Add(id);
            SaveMenuBar(menuBar with { Hidden = hidden.ToArray() });
        })).ToList();

        entries.AddRange([
            MenuEntry.Separator,
            new(Text("SolidMenuBar"), MenuKind.Check, Checked: menuBar.Solid,
                Invoke: () => SaveMenuBar(menuBar with { Solid = !menuBar.Solid })),
            new(Text("CompactMenuBar"), MenuKind.Check, Checked: menuBar.Compact,
                Invoke: () => SaveMenuBar(menuBar with { Compact = !menuBar.Compact })),
            new(Text("ClockFormat"), Submenu: [
                Clock(Text("ClockSystemFormat"), MenuBarClock.System),
                Clock(Text("ClockTwelveHour"), MenuBarClock.TwelveHour),
                Clock(Text("ClockTwentyFourHour"), MenuBarClock.TwentyFourHour),
                MenuEntry.Separator,
                new(Text("ClockSeconds"), MenuKind.Check, Checked: menuBar.ClockSeconds,
                    Invoke: () => SaveMenuBar(menuBar with { ClockSeconds = !menuBar.ClockSeconds })),
                new(Text("ClockDay"), MenuKind.Check, Checked: menuBar.ClockDay,
                    Invoke: () => SaveMenuBar(menuBar with { ClockDay = !menuBar.ClockDay }))
            ])
        ]);
        menuHost.Show(anchor, entries, menuInput);

        MenuEntry Clock(string label, MenuBarClock format) => new(label, MenuKind.Radio,
            Checked: menuBar.Clock == format, Invoke: () => SaveMenuBar(menuBar with { Clock = format }));
    }

    private void RegisterMenuTitle(Button button, Action open)
    {
        menuTitles.Add((button, open));
        button.MouseEnter += (_, _) =>
        {
            if (menuHost.Anchor != button && menuTitles.Any(title => title.Button == menuHost.Anchor))
                open();
        };
    }

    private void SwitchBarMenu(int direction)
    {
        var visible = menuTitles.Where(title => title.Button.IsVisible && title.Button.IsEnabled).ToArray();
        int current = Array.FindIndex(visible, title => title.Button == menuHost.Anchor);
        if (current < 0 || visible.Length < 2) return;
        visible[(current + direction + visible.Length) % visible.Length].Open();
    }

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

    private void ShowOverflow()
    {
        var target = WindowService.Foreground;
        RefreshForeground(target);
        var entries = new List<MenuEntry>();
        if (WindowService.IsApplicationWindow(target))
        {
            entries.Add(new MenuEntry(application.Text, Submenu: BuildAppMenu(target, NativeRoots(target))));
            if (standardMenus)
            {
                entries.Add(new MenuEntry(Text("TopBarEdit"), Submenu: AppMenuModel.StandardEdit(target)));
                entries.Add(new MenuEntry(Text("TopBarView"), Submenu: AppMenuModel.StandardView(target)));
            }
            else
                entries.AddRange(NativeRoots(target));
            entries.Add(new MenuEntry(Text("TopBarWindow"), Submenu: WindowMenu.Build(target)));
        }
        entries.Add(new MenuEntry(ShellStrings.Text("TopBarOpenFiles"), Invoke: () => Open("explorer.exe")));
        ShowBarMenu(overflowButton, entries);
    }

    private void OpenAppMenu()
    {
        notificationCenter.Close();
        var target = WindowService.Foreground;
        if (!WindowService.IsApplicationWindow(target))
            return;
        RefreshForeground(target);
        ShowBarMenu(appMenuButton, BuildAppMenu(target, NativeRoots(target)));
    }

    private IReadOnlyList<MenuEntry> BuildAppMenu(IntPtr target, IReadOnlyList<MenuEntry> native) =>
        appMenu.Build(target, application.Text, native, configured ?? new AppSettings());

    private IReadOnlyList<MenuEntry> NativeRoots(IntPtr target)
    {
        if (target != nativeMenuOwner) return [];
        if (nativeMenuGroups.Length == 0)
            return uiaMenuOwner == target ? uiaMenuRoots : [];
        return nativeMenuGroups.Select(group => new MenuEntry(group.Caption, Enabled: group.Enabled,
            Submenu: BarMenuEntries.Native(target, group))).ToArray();
    }

    private void OpenWindowMenu() =>
        ShowBarMenu(windowMenuButton, WindowMenu.Build(WindowService.Foreground));

    private void OpenHelpMenu() => ShowBarMenu(helpMenuButton, [new(Text("TopBarSearchMenus"), Invoke: OpenHelpSearch)]);

    private void OpenHelpSearch()
    {
        notificationCenter.Close();
        var target = WindowService.Foreground;
        if (!WindowService.IsApplicationWindow(target))
            return;
        menuHost.Close();
        var native = NativeRoots(target);
        var appRoots = standardMenus
            ? new MenuEntry[]
            {
                new(Text("TopBarEdit"), Submenu: AppMenuModel.StandardEdit(target)),
                new(Text("TopBarView"), Submenu: AppMenuModel.StandardView(target))
            }
            : native;
        helpSearch.Toggle(helpMenuButton, target, [
            new(application.Text, Submenu: BuildAppMenu(target, native)),
            .. appRoots,
            new(Text("TopBarWindow"), Submenu: WindowMenu.Build(target))
        ]);
    }

    private void RefreshNativeMenus(IntPtr foreground)
    {
        IntPtr root = foreground != IntPtr.Zero ? NativeAppMenu.ForWindow(foreground) : IntPtr.Zero;
        if (nativeMenuOwner != foreground || root != IntPtr.Zero && uiaMenuOwner != IntPtr.Zero)
            InvalidateUiaMenus();
        nativeMenuOwner = foreground;
        if (foreground != IntPtr.Zero && root == IntPtr.Zero && uiaMenuOwner == IntPtr.Zero && window.IsVisible)
        {
            uiaMenuOwner = foreground;
            _ = ReadUiaMenus(foreground, ++uiaRequest);
        }
        NativeAppMenuItem[] groups = root == IntPtr.Zero ? [] : NativeAppMenu.Items(root)
            .Where(item => item.Submenu != IntPtr.Zero && !string.IsNullOrWhiteSpace(item.Caption)).Take(40).ToArray();
        bool hasApp = foreground != IntPtr.Zero;
        windowMenuButton.IsEnabled = helpMenuButton.IsEnabled = hasApp;
        bool useStandardMenus = hasApp && root == IntPtr.Zero && uiaMenuRoots.Count == 0;
        if (!uiaLayoutDirty && nativeMenuGroups.SequenceEqual(groups) && standardMenus == useStandardMenus)
            return;

        uiaLayoutDirty = false;
        nativeMenuGroups = groups;
        standardMenus = useStandardMenus;
        if (menuTitles.Count > 2) menuTitles.RemoveRange(2, menuTitles.Count - 2);
        var controls = new List<UIElement> { systemButton, appMenuButton };
        foreach (var group in groups)
        {
            var caption = group.Caption;
            var button = Button(caption, caption, null);
            button.IsEnabled = group.Enabled;
            button.Click += (_, _) => OpenNativeMenu(button, group);
            RegisterMenuTitle(button, () => OpenNativeMenu(button, group));
            controls.Add(button);
        }
        foreach (var group in uiaMenuRoots)
        {
            if (group.Title is not { Length: > 0 } caption || group.Submenu is not { Count: > 0 } children)
                continue;
            AddStandardTitle(caption, owner =>
                owner == uiaMenuOwner && group.StillValid?.Invoke() != false ? children : []);
        }
        if (standardMenus)
        {
            AddStandardTitle(Text("TopBarEdit"), AppMenuModel.StandardEdit);
            AddStandardTitle(Text("TopBarView"), AppMenuModel.StandardView);
        }
        controls.Add(windowMenuButton);
        controls.Add(helpMenuButton);
        menuTitles.Add((windowMenuButton, OpenWindowMenu));
        menuTitles.Add((helpMenuButton, OpenHelpMenu));
        if (groups.Length == 0 && uiaMenuRoots.Count == 0)
            controls.Add(explorerButton);
        controls.Add(overflowButton);
        UIElement[] first = [systemButton, overflowButton, appMenuButton, windowMenuButton, helpMenuButton];
        appSlot.SetItems(controls.ToArray(), [.. first, .. controls.Except(first)]);

        void AddStandardTitle(string title, Func<IntPtr, IReadOnlyList<MenuEntry>> entries)
        {
            var button = Button(title, title, null);
            void OpenMenu() => ShowBarMenu(button, entries(WindowService.Foreground));
            button.Click += (_, _) => OpenMenu();
            RegisterMenuTitle(button, OpenMenu);
            controls.Add(button);
        }
    }

    private async System.Threading.Tasks.Task ReadUiaMenus(IntPtr owner, int request)
    {
        var groups = await uiaMenuProvider.ReadAsync(owner);
        if (request != uiaRequest || !window.IsVisible || WindowService.Foreground != owner ||
            NativeAppMenu.ForWindow(owner) != IntPtr.Zero || groups.Count == 0)
            return;

        uiaMenuRoots = groups;
        uiaLayoutDirty = true;
        if (!menuHost.IsOpen && !helpSearch.IsOpen && !notificationCenter.IsOpen)
            RefreshNativeMenus(owner);
    }

    private void InvalidateUiaMenus()
    {
        if (uiaMenuRoots.Count != 0) uiaLayoutDirty = true;
        uiaMenuRoots = [];
        uiaMenuOwner = IntPtr.Zero;
        uiaRequest++;
        uiaMenuProvider.Invalidate();
    }

    private void OpenNativeMenu(Button placement, NativeAppMenuItem group) =>
        ShowBarMenu(placement, BarMenuEntries.Native(nativeMenuOwner, group, initialize: true));

    private void ShowBarMenu(Button placement, IReadOnlyList<MenuEntry> entries)
    {
        if (menuHost.Anchor == placement)
            menuHost.Close();
        else
            menuHost.Show(placement, entries, menuInput);
    }

    internal void SetMenuInput(InputHookService? input)
    {
        if (menuInput == input) return;
        menuTap = null;
        menuSubscription?.Dispose();
        menuSubscription = null;
        menuInput = input;
        if (input is null)
        {
            menuHost.Close();
            return;
        }
        var tap = menuTap = new WindowsMenuTap();
        try
        {
            menuSubscription = input.Subscribe(key =>
            {
                if (menuTap != tap || !tap.Released(key, InputInjection.Held, Environment.TickCount64) ||
                    !InputInjection.FinishMenuTap((ushort)key.Code))
                    return false;
                window.Dispatcher.BeginInvoke(() =>
                {
                    if (menuTap == tap && window.IsVisible) ToggleSystemMenu(true);
                }, DispatcherPriority.Input);
                return true;
            }, tap.Mouse);
        }
        catch (Win32Exception error) { SettingsStore.Log(error); }
    }

    private void ToggleSystemMenu(bool keyboard)
    {
        notificationCenter.Close();
        if (!systemButton.IsVisible)
            return;
        if (menuHost.IsOpen && menuHost.Anchor == systemButton)
        {
            menuHost.Close();
            return;
        }

        menuHost.Show(systemButton, systemMenu.Build(showSettings, configured?.RecentItemsClearedAt, ClearRecentItems), menuInput, keyboard);
    }

    private static string NotificationCenterTitle =>
        ShellStrings.Text("IslandNotifications") + " · " + ShellStrings.Text("IslandCalendar");

    private void ToggleNotificationCenter()
    {
        if (notificationCenter.IsOpen)
        {
            notificationCenter.Close();
            return;
        }
        menuHost.Close();
        helpSearch.Close();
        controlCenter?.Close();
        var widgets = (notificationWidgets?.Invoke() ?? []).Select(widget => widget with
        {
            Open = () =>
            {
                notificationCenter.Close();
                widget.Open();
            }
        }).ToArray();
        notificationCenter.Show(window, NotificationCenterTitle, () => new NotificationCenterView(
            () => configured ?? new AppSettings(), widgets, () =>
            {
                notificationCenter.Close();
                Open("ms-settings:dateandtime");
            }));
    }

    private void ToggleControlCenter()
    {
        notificationCenter.Close();
        if (controlCenter is { } current)
        {
            current.Close();
            return;
        }
        if (!controlCenterButton.IsVisible)
            return;
        var screen = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle);
        var content = new ControlCenterView(LaunchFromControlCenter, screen.DeviceName, keepAwake, capture);
        var panel = OverlayHost.Create(ShellStrings.Text("ControlCenterTitle"), true, 336, 240);
        GlassHost.Apply(panel, GlassKind.Acrylic, CornerTier.Region, 20);
        panel.Owner = window;
        panel.WindowStartupLocation = WindowStartupLocation.Manual;
        panel.SizeToContent = SizeToContent.Height;
        panel.Content = content.Root;
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Loaded += (_, _) =>
            panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        panel.SizeChanged += (_, _) => QueueControlCenterPlacement();
        panel.DpiChanged += (_, _) =>
        {
            lastControlCenterPlacement = null;
            QueueControlCenterPlacement();
        };
        panel.SourceInitialized += (_, _) =>
        {
            PositionControlCenter(panel);
        };
        bool closing = false;
        panel.Closing += (_, _) => closing = true;
        panel.Deactivated += (_, _) =>
        {
            if (!closing)
                panel.Close();
        };
        panel.Closed += (_, _) =>
        {
            window.LayoutUpdated -= ControlCenterAnchorChanged;
            content.Dispose();
            if (controlCenter == panel)
            {
                controlCenter = null;
                lastControlCenterPlacement = null;
            }
        };
        panel.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            panel.Close();
        };
        controlCenter = panel;
        window.LayoutUpdated += ControlCenterAnchorChanged;
        if (Theme.Environment.MotionOn)
        {
            var translation = new TranslateTransform(0, 8);
            content.Root.RenderTransform = translation;
            panel.Loaded += (_, _) =>
            {
                var duration = TimeSpan.FromMilliseconds(90);
                content.Root.BeginAnimation(UIElement.OpacityProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0, 1, duration));
                translation.BeginAnimation(TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(8, 0, duration));
            };
        }
        panel.Show();
    }

    private void ControlCenterAnchorChanged(object? sender, EventArgs args) => QueueControlCenterPlacement();

    private void QueueControlCenterPlacement()
    {
        if (controlCenter is not { } panel || pendingControlCenterPlacement == panel)
            return;
        pendingControlCenterPlacement = panel;
        window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (pendingControlCenterPlacement == panel) pendingControlCenterPlacement = null;
            if (controlCenter != panel) return;
            if (!controlCenterButton.IsVisible) panel.Close();
            else PositionControlCenter(panel);
        }));
    }

    private void PositionControlCenter(Window panel)
    {
        var handle = new WindowInteropHelper(panel).Handle;
        if (handle == IntPtr.Zero || !controlCenterButton.IsVisible)
            return;
        var anchor = window.PointToScreen(new Point(window.ActualWidth - 8, window.ActualHeight));
        var area = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        panel.MaxHeight = Math.Max(1, area.Height / scale * .7);
        int width = (int)Math.Round(panel.Width * scale);
        int height = (int)Math.Ceiling((panel.ActualHeight > 0 ? panel.ActualHeight : panel.Height) * scale);
        var position = ControlCenterPosition(anchor, area, width, height, scale);
        if (lastControlCenterPlacement != position &&
            PInvoke.SetWindowPos(new HWND(handle), new HWND(new IntPtr(-1)),
                position.X, position.Y, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE))
            lastControlCenterPlacement = position;
    }

    internal static System.Drawing.Point ControlCenterPosition(Point anchor, Rectangle area, int width, int height, double scale)
    {
        int gap = (int)Math.Round(8 * scale);
        int left = area.Left + gap;
        int top = area.Top + gap;
        return new System.Drawing.Point(
            Math.Clamp((int)Math.Round(anchor.X) - width, left, Math.Max(left, area.Right - width - gap)),
            Math.Clamp((int)Math.Round(anchor.Y) + gap, top, Math.Max(top, area.Bottom - height - gap)));
    }

    private void LaunchFromControlCenter(string uri)
    {
        controlCenter?.Close();
        Open(uri);
    }

    private void RefreshBackdrop()
    {
        if (window.IsLoaded) ApplyTopBarBackdrop();
    }

    private void ApplyTopBarBackdrop()
    {
        bool glass = ApplyBackdrop(window, Theme.Environment.HighContrast, Theme.Environment.TransparencyOn && !menuBar.Solid, corners: 1);
        if (glass)
            barPlate.SetResourceReference(Border.BackgroundProperty, "Glass.Plate");
        else
            barPlate.Background = Brushes.Transparent;
    }

    private static bool ApplyBackdrop(Window targetWindow, bool highContrast, bool effectsEnabled, int corners)
    {
        if (highContrast)
        {
            targetWindow.SetResourceReference(Control.BackgroundProperty, SystemColors.WindowBrushKey);
            targetWindow.SetResourceReference(Control.ForegroundProperty, SystemColors.WindowTextBrushKey);
        }
        else
        {
            targetWindow.SetResourceReference(Control.BackgroundProperty, "ShellSurface");
            targetWindow.SetResourceReference(Control.ForegroundProperty, "ShellForeground");
        }
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            return false;

        var source = HwndSource.FromHwnd(new WindowInteropHelper(targetWindow).Handle);
        if (source?.CompositionTarget is not { } target)
            return false;
        int dark = Theme.Environment.IsDark ? 1 : 0;
        DwmSetWindowAttribute(source.Handle, 33, in corners, sizeof(int));
        if (!highContrast && effectsEnabled)
        {
            int acrylic = 3;
            var extended = new Margins(-1, -1, -1, -1);
            DwmSetWindowAttribute(source.Handle, 20, in dark, sizeof(int));
            if (DwmExtendFrameIntoClientArea(source.Handle, in extended) >= 0 &&
                DwmSetWindowAttribute(source.Handle, 38, in acrylic, sizeof(int)) >= 0)
            {
                target.BackgroundColor = Colors.Transparent;
                targetWindow.Background = Brushes.Transparent;
                return true;
            }
        }
        int none = 1;
        var standard = new Margins(0, 0, 0, 0);
        DwmSetWindowAttribute(source.Handle, 38, in none, sizeof(int));
        DwmExtendFrameIntoClientArea(source.Handle, in standard);
        target.BackgroundColor = ((SolidColorBrush)targetWindow.Background).Color;
        return false;
    }

    private static Button Button(string caption, string name, Action? action, bool icon = false)
    {
        var button = new Button { Content = caption, Style = OverlayHost.ShellStyle("IslandTopBarButton"),
            FontFamily = new FontFamily(icon ? "Segoe Fluent Icons, Segoe MDL2 Assets" : "Segoe UI"),
            ToolTip = name };
        AutomationProperties.SetName(button, name);
        if (action is not null)
            button.Click += (_, _) => action();
        return button;
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception error) { SettingsStore.Log(error); }
    }

    public void Dispose()
    {
        StopWatching();
        menuHost.Dispose();
        systemMenu.Dispose();
        appMenu.Dispose();
        helpSearch.Dispose();
        notificationCenter.Dispose();
        InvalidateUiaMenus();
        uiaMenuProvider.Dispose();
        SetMenuInput(null);
        layout.LayoutUpdated -= CompactLayoutUpdated;
        Theme.Environment.Changed -= RefreshBackdrop;
        controlCenter?.Close();
        ReleaseReservation();
        window.Close();
    }

    private void ReleaseReservation()
    {
        if (!registered)
            return;
        registered = false;
        reserved = Rectangle.Empty;
        var data = new AppBarData(new WindowInteropHelper(window).Handle);
        SHAppBarMessage(1, ref data);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData(IntPtr handle)
    {
        internal uint Size = (uint)Marshal.SizeOf<AppBarData>();
        internal IntPtr Window = handle;
        internal uint Callback;
        internal uint Edge;
        internal NativeRect Bounds;
        internal IntPtr Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct NativeRect(int Left, int Top, int Right, int Bottom)
    {
        internal readonly Rectangle Rectangle => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("shell32.dll")]
    private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect bounds);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Margins(int Left, int Right, int Top, int Bottom);
    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, in Margins margins);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, in int value, int size);
}
