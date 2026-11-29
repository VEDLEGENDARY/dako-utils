using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
using NAudio.CoreAudioApi;
using Windows.Networking.Connectivity;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Rectangle = System.Drawing.Rectangle;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed class IslandTopBar : IDisposable
{
    private const double Height = 28;
    private static readonly int AppBarMessage = RegisterWindowMessage("Dako.IslandTopBar.AppBar");
    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Window window;
    private readonly UISettings appearance = new();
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
    private readonly Button explorerButton;
    private readonly Button controlCenterButton;
    private readonly ColumnDefinition notchSpace = new();
    private const double NotchClearance = 9;
    private readonly Grid layout;
    private readonly TopBarControlRow appSlot;
    private readonly TopBarControlRow statusSlot;
    private readonly Action? compactRoomChanged;
    private double previousCompactRoom = double.NaN;
    private readonly Action reposition;
    private Rectangle reserved;
    private bool registered;
    private bool positionQueued;
    private uint foregroundProcess;
    private IntPtr nativeMenuOwner;
    private NativeAppMenuItem[] nativeMenuGroups = [];
    private ContextMenu? appMenu;
    private Window? controlCenter;
    private Window? pendingControlCenterPlacement;
    private System.Drawing.Point? lastControlCenterPlacement;
    private long nextStatusUpdate;

    internal IslandTopBar(Action? showSettings, Action reposition, Action? compactRoomChanged = null,
        Func<QuickToolsFeature?>? commandBar = null)
    {
        this.showSettings = showSettings;
        this.reposition = reposition;
        this.compactRoomChanged = compactRoomChanged;
        window = OverlayHost.Create("Dako Top Bar", false, 600, Height);
        OverlayHost.ExcludeFromCapture(window);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.DpiChanged += (_, _) => QueuePosition();
        window.Closing += (_, _) => ReleaseReservation();
        window.SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(OnMessage);
            ApplyTopBarBackdrop();
        };

        layout = new Grid { Margin = new Thickness(12, 0, 12, 0) };
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(notchSpace);
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });

        systemButton = Button("", ShellStrings.Text("SystemMenu"), () => ToggleSystemMenu(false));
        var systemMark = new System.Windows.Shapes.Path { Width = 14, Height = 14,
            Data = Geometry.Parse("M0,0h6v6h-6z M8,0h6v6h-6z M0,8h6v6h-6z M8,8h6v6h-6z") };
        systemMark.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(Control.Foreground)) { Source = systemButton });
        systemButton.Content = systemMark;
        application = new TextBlock { Text = "Desktop", FontSize = 13,
            FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        appMenuButton = Button("", "Active application", OpenAppMenu);
        appMenuButton.Content = application;
        appMenuButton.MaxWidth = 180;
        appMenuButton.IsEnabled = false;
        explorerButton = Button("Files", "Open File Explorer", () => Open("explorer.exe"));
        appSlot = new TopBarControlRow([systemButton, appMenuButton, explorerButton], [systemButton, appMenuButton, explorerButton],
            alignRight: false, flexible: appMenuButton, minimumFlexibleWidth: 56);
        layout.Children.Add(appSlot);

        batteryButton = Button("\uE83F", "Power and battery", () => Open("ms-settings:powersleep"), icon: true);
        networkButton = Button("\uE871", "Network settings", () => Open("ms-settings:network-status"), icon: true);
        var search = Button("\uE721", ShellStrings.Text("SearchAppsFiles"), () =>
        {
            if (commandBar?.Invoke() is { } command) command.Open();
            else if (!InputInjection.OpenSearch()) Open("search-ms:");
        }, icon: true);
        controlCenterButton = Button("", "Control Center", ToggleControlCenter);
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
        dateButton = Button("", "Date and time settings", () => Open("ms-settings:dateandtime"));
        timeButton = Button("", "Date and time settings", () => Open("ms-settings:dateandtime"));
        clock = new TextBlock();
        compactClock = new TextBlock();
        dateButton.Content = clock;
        timeButton.Content = compactClock;
        statusSlot = new TopBarControlRow(
            [batteryButton, networkButton, search, controlCenterButton, dateButton, timeButton],
            [dateButton, timeButton, controlCenterButton, networkButton, batteryButton, search],
            alignRight: true, alternatives: (dateButton, timeButton));
        Grid.SetColumn(statusSlot, 2);
        layout.Children.Add(statusSlot);
        window.Content = layout;
        layout.LayoutUpdated += CompactLayoutUpdated;
        SystemParameters.StaticPropertyChanged += SystemAppearanceChanged;
        appearance.AdvancedEffectsEnabledChanged += AdvancedEffectsChanged;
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
            window.Show();
        // Use the visible HWND as the anchor after WPF and the shell have applied placement.
        return GetWindowRect(handle, out var placed) && placed.Rectangle is { Width: > 0, Height: > 0 } bounds
            ? bounds : area;

        Rectangle Move(uint dpi)
        {
            int height = (int)Math.Round(Height * (dpi == 0 ? 1 : dpi / 96d));
            var area = Reserve(handle, display, height) ?? new Rectangle(workingArea.Location,
                new System.Drawing.Size(workingArea.Width, height));
            var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
            if (GetWindowRect(handle, out var actual) && actual.Rectangle == area)
                flags |= SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
            PInvoke.SetWindowPos(hwnd, new HWND(new IntPtr(-1)), area.Left, area.Top, area.Width, area.Height, flags);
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
        SetMenuInput(null);
        if (appMenu is not null)
            appMenu.IsOpen = false;
        controlCenter?.Close();
        window.Hide();
        ReleaseReservation();
    }

    internal void Refresh(IntPtr foreground)
    {
        var now = DateTime.Now;
        var time = now.ToString("t");
        var date = now.ToString("ddd MMM d") + "  " + time;
        if (clock.Text != date)
        {
            clock.Text = date;
            compactClock.Text = time;
            AutomationProperties.SetName(dateButton, "Date and time settings, " + date);
            AutomationProperties.SetName(timeButton, "Date and time settings, " + date);
            timeButton.ToolTip = date;
        }
        if (Environment.TickCount64 >= nextStatusUpdate)
        {
            nextStatusUpdate = Environment.TickCount64 + 5000;
            RefreshStatus();
        }
        if (appMenu?.IsOpen == true)
            return;
        uint processId = WindowService.IsApplicationWindow(foreground) ? WindowService.ProcessId(foreground) : 0;
        RefreshNativeMenus(processId == 0 ? IntPtr.Zero : foreground);
        appMenuButton.IsEnabled = processId != 0;
        if (processId == foregroundProcess)
            return;
        foregroundProcess = processId;
        string title = "Desktop";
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
        AutomationProperties.SetName(appMenuButton, title + " window actions");
    }

    private void RefreshStatus()
    {
        var power = Forms.SystemInformation.PowerStatus;
        var charge = power.BatteryChargeStatus;
        if (charge == Forms.BatteryChargeStatus.Unknown || charge.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery))
            batteryButton.Visibility = Visibility.Collapsed;
        else
        {
            if (batteryButton.Visibility == Visibility.Collapsed)
                batteryButton.Visibility = Visibility.Hidden;
            var fraction = power.BatteryLifePercent;
            var charging = charge.HasFlag(Forms.BatteryChargeStatus.Charging);
            var description = "Battery " + fraction.ToString("P0");
            if (charging)
                description += ", charging";
            else if (power.PowerLineStatus == Forms.PowerLineStatus.Online)
                description += ", plugged in";
            SetStatus(batteryButton, BatteryGlyph(fraction, charging), description);
        }

        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            var level = profile?.GetNetworkConnectivityLevel() ?? NetworkConnectivityLevel.None;
            var description = level switch
            {
                NetworkConnectivityLevel.InternetAccess => "Internet access",
                NetworkConnectivityLevel.ConstrainedInternetAccess => "Limited internet access",
                NetworkConnectivityLevel.LocalAccess => "Local network only",
                _ => "Network disconnected"
            };
            var wifi = profile?.IsWlanConnectionProfile == true;
            var glyph = level == NetworkConnectivityLevel.None ? "\uE871" : wifi ? "\uE701" : "\uE839";
            SetStatus(networkButton, glyph, wifi && level != NetworkConnectivityLevel.None ? "Wi-Fi, " + description : description);
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            SetStatus(networkButton, "\uE871", "Network status unavailable");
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

    private void OpenAppMenu()
    {
        var target = WindowService.Foreground;
        if (!WindowService.IsApplicationWindow(target))
            return;
        ShowAppMenu(CreateAppMenu(target));
    }

    private void RefreshNativeMenus(IntPtr foreground)
    {
        nativeMenuOwner = foreground;
        IntPtr root = foreground != IntPtr.Zero ? NativeAppMenu.ForWindow(foreground) : IntPtr.Zero;
        NativeAppMenuItem[] groups = root == IntPtr.Zero ? [] : NativeAppMenu.Items(root)
            .Where(item => item.Submenu != IntPtr.Zero && !string.IsNullOrWhiteSpace(item.Caption)).Take(12).ToArray();
        if (nativeMenuGroups.SequenceEqual(groups))
            return;

        nativeMenuGroups = groups;
        var controls = new List<UIElement> { systemButton, appMenuButton };
        foreach (var group in groups)
        {
            var caption = group.Caption;
            var button = Button(caption, caption, null);
            button.IsEnabled = group.Enabled;
            button.Click += (_, _) => OpenNativeMenu(button, group);
            controls.Add(button);
        }
        if (groups.Length == 0)
            controls.Add(explorerButton);
        var order = controls.ToArray();
        appSlot.SetItems(order, order);
    }

    private void OpenNativeMenu(Button placement, NativeAppMenuItem group)
    {
        var owner = nativeMenuOwner;
        if (WindowService.Foreground == owner && CreateNativeMenu(placement, owner, group) is { HasItems: true } menu)
            ShowAppMenu(menu);
    }

    private static ContextMenu? CreateNativeMenu(Button placement, IntPtr owner, NativeAppMenuItem group)
    {
        var process = WindowService.ProcessId(owner);
        bool GroupCurrent() => process != 0 && WindowService.IsApplicationWindow(owner) &&
            WindowService.ProcessId(owner) == process && NativeAppMenu.ForWindow(owner) == group.Parent && NativeAppMenu.IsCurrent(group);

        if (!GroupCurrent())
            return null;
        var menu = new ContextMenu { PlacementTarget = placement, Placement = PlacementMode.Bottom };
        int remaining = 160;
        AddItems(menu.Items, group.Submenu, GroupCurrent, 0);
        return menu;

        void AddItems(ItemCollection items, IntPtr parent, Func<bool> parentCurrent, int depth)
        {
            bool separator = false;
            foreach (var entry in NativeAppMenu.Items(parent))
            {
                if (remaining <= 0)
                    return;
                if (entry.Separator)
                {
                    separator = items.Count > 0;
                    continue;
                }
                var caption = entry.Caption;
                if (string.IsNullOrWhiteSpace(caption) || (!entry.CanInvoke && entry.Submenu == IntPtr.Zero))
                    continue;
                remaining--;
                var item = new MenuItem { Header = new TextBlock { Text = caption }, InputGestureText = entry.Shortcut,
                    IsEnabled = entry.Enabled, IsChecked = entry.Checked, IsCheckable = entry.Checked };
                AutomationProperties.SetName(item, caption);
                bool EntryCurrent() => parentCurrent() && NativeAppMenu.IsCurrent(entry);
                if (entry.Submenu != IntPtr.Zero)
                {
                    if (depth < 5)
                        AddItems(item.Items, entry.Submenu, EntryCurrent, depth + 1);
                    if (!item.HasItems)
                        item.IsEnabled = false;
                }
                else
                {
                    item.Click += (_, _) =>
                    {
                        if (parentCurrent())
                            NativeAppMenu.Invoke(owner, entry);
                    };
                }
                if (separator)
                    items.Add(new Separator());
                separator = false;
                items.Add(item);
            }
        }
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
            if (appMenu is { IsOpen: true } menu && menu.PlacementTarget == systemButton)
                menu.IsOpen = false;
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
        if (!systemButton.IsVisible)
            return;
        if (appMenu is { IsOpen: true } current && current.PlacementTarget == systemButton)
        {
            current.IsOpen = false;
            return;
        }
        var menu = new ContextMenu
        {
            PlacementTarget = systemButton,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 3
        };
        bool styled = !SystemParameters.HighContrast;
        if (styled)
        {
            menu.Style = OverlayHost.ShellStyle("SystemMenu");
            if (!appearance.AdvancedEffectsEnabled)
                menu.Resources["SystemMenuSurface"] = OverlayHost.ShellBrush("ShellSurface");
        }
        var about = Command(menu.Items, ShellStrings.Text("AboutPC"), () => Open("ms-settings:about"));
        Command(menu.Items, ShellStrings.Text("SystemSettings"), () => Open("ms-settings:"));
        if (showSettings is not null)
            Command(menu.Items, ShellStrings.Text("DakoSettingsMenu"), showSettings);
        Separator(menu.Items);
        var recent = Command(menu.Items, ShellStrings.Text("RecentItems"));
        var recentFolder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        foreach (var path in RecentShortcuts(recentFolder))
            Command(recent.Items, Path.GetFileNameWithoutExtension(path), () => Open(path));
        if (recent.HasItems)
            Separator(recent.Items);
        Command(recent.Items, ShellStrings.Text("OpenRecentFolder"), () => Open(recentFolder)).IsEnabled =
            Directory.Exists(recentFolder);
        Command(menu.Items, ShellStrings.Text("TaskManagerMenu"), () => Open("taskmgr.exe"));
        Separator(menu.Items);
        Command(menu.Items, ShellStrings.Text("LockPC"), QuickToggles.Lock);
        Command(menu.Items, ShellStrings.Text("PowerOptionsMenu"), ShowPowerDialog);
        if (keyboard)
            menu.Opened += (_, _) => about.Focus();
        ShowAppMenu(menu);

        MenuItem Command(ItemCollection items, string caption, Action? run = null)
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = caption, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            if (styled)
                item.Style = OverlayHost.ShellStyle("SystemMenuItem");
            AutomationProperties.SetName(item, caption);
            if (run is not null)
                item.Click += (_, _) => run();
            items.Add(item);
            return item;
        }

        void Separator(ItemCollection items)
        {
            var separator = new Separator();
            if (styled)
                separator.Style = OverlayHost.ShellStyle("SystemMenuSeparator");
            items.Add(separator);
        }
    }

    internal static string[] RecentShortcuts(string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return [];
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*.lnk")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .Select(file => file.FullName)
                .ToArray();
        }
        catch (DirectoryNotFoundException) { return []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
            return [];
        }
    }

    private static void ShowPowerDialog()
    {
        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!);
            ((dynamic)shell!).ShutdownWindows();
        }
        catch (COMException) { Open("ms-settings:powersleep"); }
        finally { if (shell is not null) Marshal.ReleaseComObject(shell); }
    }

    private void ShowAppMenu(ContextMenu menu)
    {
        if (appMenu is { } previous)
            previous.IsOpen = false;
        appMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (appMenu == menu)
                appMenu = null;
        };
        menu.IsOpen = true;
    }

    private ContextMenu CreateAppMenu(IntPtr target)
    {
        uint process = WindowService.ProcessId(target);
        var menu = new ContextMenu { PlacementTarget = appMenuButton, Placement = PlacementMode.Bottom };
        Add("Restore Window", WindowService.RestoreWindow);
        Add("Minimize Window", WindowService.Minimize);
        Add("Maximize Window", WindowService.Maximize);
        menu.Items.Add(new Separator());
        Add("Close Window", WindowService.Close);
        return menu;

        void Add(string caption, Func<IntPtr, bool> command)
        {
            var item = new MenuItem { Header = caption };
            item.Click += (_, _) =>
            {
                if (process != 0 && WindowService.ProcessId(target) == process)
                    command(target);
            };
            menu.Items.Add(item);
        }
    }

    private void ToggleControlCenter()
    {
        if (controlCenter is { } current)
        {
            current.Close();
            return;
        }
        if (!controlCenterButton.IsVisible)
            return;
        AudioService? audio = null;
        try { audio = new AudioService(); }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            SettingsStore.Log(error);
        }
        var content = BuildControlCenter(audio, out var refreshSound);
        var panel = OverlayHost.Create("Dako Control Center", true, content.Width, 240);
        panel.Owner = window;
        panel.WindowStartupLocation = WindowStartupLocation.Manual;
        panel.SizeToContent = SizeToContent.Height;
        panel.Content = content;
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
            ApplyControlCenterBackdrop(panel);
            PositionControlCenter(panel);
        };
        bool closing = false;
        panel.Closing += (_, _) => closing = true;
        panel.Deactivated += (_, _) =>
        {
            if (!closing)
                panel.Close();
        };
        DispatcherTimer? soundUpdates = null;
        if (refreshSound is not null)
        {
            soundUpdates = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
                { Interval = TimeSpan.FromSeconds(1) };
            soundUpdates.Tick += (_, _) => refreshSound();
            panel.Loaded += (_, _) => soundUpdates.Start();
        }
        panel.Closed += (_, _) =>
        {
            window.LayoutUpdated -= ControlCenterAnchorChanged;
            soundUpdates?.Stop();
            audio?.Dispose();
            if (controlCenter == panel)
            {
                controlCenter = null;
                lastControlCenterPlacement = null;
            }
        };
        content.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            panel.Close();
        };
        controlCenter = panel;
        window.LayoutUpdated += ControlCenterAnchorChanged;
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
        var anchor = controlCenterButton.PointToScreen(new Point(controlCenterButton.ActualWidth, controlCenterButton.ActualHeight));
        var area = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        panel.MaxHeight = Math.Max(1, area.Height / scale - 10);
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
        int gap = (int)Math.Round(5 * scale);
        int left = area.Left + gap;
        int top = area.Top + gap;
        return new System.Drawing.Point(
            Math.Clamp((int)Math.Round(anchor.X) - width, left, Math.Max(left, area.Right - width - gap)),
            Math.Clamp((int)Math.Round(anchor.Y) + gap, top, Math.Max(top, area.Bottom - height - gap)));
    }

    private void ApplyControlCenterBackdrop(Window panel)
    {
        var acrylic = ApplyBackdrop(panel, SystemParameters.HighContrast, appearance.AdvancedEffectsEnabled, corners: 2);
        if (panel.Content is Border content)
        {
            content.Background = acrylic ? Brushes.Transparent : panel.Background;
            if (content.Child is ScrollViewer scroll)
                scroll.Foreground = panel.Foreground;
        }
    }

    private Border BuildControlCenter(AudioService? audio, out Action? refreshSound)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Control Center", FontSize = 17, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 10) });
        var tiles = new UniformGrid { Columns = 2, Rows = 2 };
        AddLink("Wi-Fi", "ms-settings:network-wifi");
        AddLink("Bluetooth", "ms-settings:bluetooth");
        AddLink("Display", "ms-settings:display");
        AddLink("Notifications", "ms-settings:notifications");
        stack.Children.Add(tiles);

        refreshSound = null;
        if (audio is not null)
            stack.Children.Add(BuildSoundControls(audio, out refreshSound));
        var sound = new Button { Content = "Sound settings", Style = OverlayHost.ShellStyle("ShellButton"),
            Margin = new Thickness(2, 8, 2, 0) };
        sound.Click += (_, _) => LaunchFromControlCenter("ms-settings:sound");
        stack.Children.Add(sound);
        return new Border { Width = 304, Padding = new Thickness(12), CornerRadius = new CornerRadius(18),
            Background = OverlayHost.ShellBrush("ShellSurface"),
            BorderBrush = OverlayHost.ShellBrush("ShellBorder"), BorderThickness = new Thickness(1),
            Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };

        void AddLink(string title, string uri)
        {
            var tile = new Button { Content = title, Style = OverlayHost.ShellStyle("ShellButton"),
                Margin = new Thickness(2), MinHeight = 42 };
            tile.Click += (_, _) => LaunchFromControlCenter(uri);
            tiles.Children.Add(tile);
        }
    }

    private static StackPanel BuildSoundControls(AudioService audio, out Action refresh)
    {
        var sound = new StackPanel { Margin = new Thickness(2, 10, 2, 0) };
        var deviceRows = new StackPanel { Margin = new Thickness(0, 5, 0, 3) };
        var outputLabel = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        var outputList = new ScrollViewer { Content = deviceRows, MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var outputs = new Expander { Header = outputLabel, Foreground = Brushes.White, Content = outputList };
        sound.Children.Add(outputs);
        var volumeRow = new DockPanel();
        var mute = new Button { Style = OverlayHost.ShellStyle("ShellButton"), Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(6, 2, 6, 2) };
        DockPanel.SetDock(mute, Dock.Left);
        volumeRow.Children.Add(mute);
        var volume = new Slider { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5,
            VerticalAlignment = VerticalAlignment.Center, Style = OverlayHost.ShellStyle("MixerSlider") };
        AutomationProperties.SetName(volume, "Output volume");
        volumeRow.Children.Add(volume);
        sound.Children.Add(volumeRow);
        var status = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        sound.Children.Add(status);

        AudioEndpoint? selected = null;
        bool refreshing = false;
        var choices = new System.Collections.Generic.List<(RadioButton Button, AudioEndpoint Endpoint)>();
        RefreshDevices();
        outputs.Expanded += (_, _) => RefreshDevices();
        mute.Click += (_, _) =>
        {
            RefreshDevices();
            if (mute.IsEnabled)
                Apply(endpoint => audio.SetEndpoint(endpoint.Id, mute: !endpoint.Muted), refresh: true);
        };
        volume.ValueChanged += (_, args) =>
        {
            if (!refreshing)
                Apply(endpoint => audio.SetEndpoint(endpoint.Id, volume: (float)(args.NewValue / 100)), refresh: false);
        };
        refresh = () =>
        {
            if (!volume.IsMouseCaptureWithin)
                RefreshDevices();
        };
        return sound;

        void RefreshDevices()
        {
            refreshing = true;
            try
            {
                var devices = audio.Endpoints(DataFlow.Render);
                var active = audio.Default(DataFlow.Render);
                selected = devices.FirstOrDefault(device => AudioService.SameEndpoint(device.Id, active));
                if (!choices.Select(choice => choice.Endpoint.Id).SequenceEqual(devices.Select(device => device.Id)))
                {
                    deviceRows.Children.Clear();
                    choices.Clear();
                    foreach (var device in devices)
                    {
                        var choice = new RadioButton { Content = device.Name, Foreground = Brushes.White,
                            Margin = new Thickness(4, 3, 4, 3) };
                        choice.Click += (_, _) => SelectOutput(device.Id);
                        choices.Add((choice, device));
                        deviceRows.Children.Add(choice);
                    }
                }
                foreach (var choice in choices)
                    choice.Button.IsChecked = AudioService.SameEndpoint(choice.Endpoint.Id, active);
                outputLabel.Text = selected is null ? "Sound Output" : "Sound Output · " + selected.Name;
                mute.Content = selected?.Muted == true ? "Unmute" : "Mute";
                volume.Value = (selected?.Volume ?? 0) * 100;
                volume.IsEnabled = mute.IsEnabled = selected is not null;
                status.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
                status.Text = "No active sound output.";
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
                SettingsStore.Log(error);
                volume.IsEnabled = mute.IsEnabled = false;
                ShowError();
            }
            finally { refreshing = false; }
        }

        void SelectOutput(string id)
        {
            bool failed = false;
            try
            {
                if (!AudioService.SameEndpoint(audio.Default(DataFlow.Render), id))
                    audio.Switch(id, DataFlow.Render);
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
                SettingsStore.Log(error);
                failed = true;
            }
            RefreshDevices();
            if (failed)
                ShowError();
        }

        void Apply(Action<AudioEndpoint> write, bool refresh)
        {
            if (selected is null)
                return;
            try
            {
                if (!AudioService.SameEndpoint(audio.Default(DataFlow.Render), selected.Id))
                {
                    RefreshDevices();
                    return;
                }
                write(selected);
                if (refresh)
                    RefreshDevices();
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
                SettingsStore.Log(error);
                RefreshDevices();
                ShowError();
            }
        }

        void ShowError()
        {
            status.Text = "Windows audio settings are unavailable.";
            status.Visibility = Visibility.Visible;
        }
    }

    private void LaunchFromControlCenter(string uri)
    {
        controlCenter?.Close();
        Open(uri);
    }

    private void SystemAppearanceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
            QueueBackdropRefresh();
    }

    private void AdvancedEffectsChanged(UISettings sender, object args) => QueueBackdropRefresh();

    private void QueueBackdropRefresh()
    {
        _ = window.Dispatcher.BeginInvoke(() =>
        {
            if (window.IsLoaded)
                ApplyTopBarBackdrop();
            if (controlCenter is { IsLoaded: true } panel)
                ApplyControlCenterBackdrop(panel);
        });
    }

    private void ApplyTopBarBackdrop() =>
        ApplyBackdrop(window, SystemParameters.HighContrast, appearance.AdvancedEffectsEnabled, corners: 1);

    private static bool ApplyBackdrop(Window targetWindow, bool highContrast, bool effectsEnabled, int corners)
    {
        if (highContrast)
        {
            targetWindow.SetResourceReference(Control.BackgroundProperty, SystemColors.WindowBrushKey);
            targetWindow.SetResourceReference(Control.ForegroundProperty, SystemColors.WindowTextBrushKey);
        }
        else
        {
            targetWindow.Background = OverlayHost.ShellBrush("ShellSurface");
            targetWindow.Foreground = OverlayHost.ShellBrush("ShellForeground");
        }
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            return false;

        var source = HwndSource.FromHwnd(new WindowInteropHelper(targetWindow).Handle);
        if (source?.CompositionTarget is not { } target)
            return false;
        int dark = 1;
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
        SetMenuInput(null);
        layout.LayoutUpdated -= CompactLayoutUpdated;
        SystemParameters.StaticPropertyChanged -= SystemAppearanceChanged;
        appearance.AdvancedEffectsEnabledChanged -= AdvancedEffectsChanged;
        if (appMenu is not null)
            appMenu.IsOpen = false;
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
