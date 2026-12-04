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

internal sealed partial class IslandTopBar : IDisposable
{
    private const double Height = 28;
    private readonly AppBarReservation appBar = new("Dako.IslandTopBar.AppBar");
    private readonly Window window;
    private readonly RollingText clock;
    private readonly RollingText compactClock;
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
    private readonly WindowTilingMotion windowTiling = new();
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
        window.Closing += (_, _) => appBar.Release();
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
            Data = Dako.Icons.IconRegistry.SystemTilesMark };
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
            Data = Dako.Icons.IconRegistry.ControlCenterMark,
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
        clock = new RollingText(() => menuBar.ClockSeconds, fontSize: 12, lineHeight: 17, announceChanges: false);
        compactClock = new RollingText(() => menuBar.ClockSeconds, fontSize: 12, lineHeight: 17, announceChanges: false);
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
        return AppBarReservation.TryGetWindowBounds(handle, out var bounds) && bounds is { Width: > 0, Height: > 0 }
            ? bounds : area;

        Rectangle Move(uint dpi)
        {
            int height = (int)Math.Round(window.Height * (dpi == 0 ? 1 : dpi / 96d));
            var area = appBar.ReserveTop(handle, display, height) ?? new Rectangle(workingArea.Location,
                new System.Drawing.Size(workingArea.Width, height));
            if (AppBarReservation.TryGetWindowBounds(handle, out var actual) && actual == area)
                return area;
            PInvoke.SetWindowPos(hwnd, new HWND(new IntPtr(-1)), area.Left, area.Top, area.Width, area.Height,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            return area;
        }
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (appBar.HandleMessage(message, wParam))
            QueuePosition();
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
        appBar.Release();
    }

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
        windowTiling.Dispose();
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
        appBar.Release();
        window.Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Margins(int Left, int Right, int Top, int Bottom);
    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, in Margins margins);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, in int value, int size);
}
