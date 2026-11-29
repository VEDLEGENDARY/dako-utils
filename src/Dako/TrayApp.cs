using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed class TrayApp : IDisposable
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly SettingsStore store = new();
    private readonly FeatureRegistry features;
    private IntPtr panelTarget;
    private readonly WindowEvents foregroundEvents;
    private readonly HotkeyService hotkeys = new();
    private readonly InputHookService input = new();
    private readonly Forms.NotifyIcon tray;
    private readonly Window flyout;
    private System.Drawing.Point panelAnchor;
    private string? panelSection;
    private TabControl? panelTabs;
    private readonly Dictionary<string, double> panelScrollOffsets = new(StringComparer.Ordinal);
    private AppSettings settings = new();
    private Window? preferences;
    private Window? updatesWindow;
    private Window? recordingSupport;
    private string featureSearch = "";
    private int featureFilter;
    private bool disposed;

    internal TrayApp()
    {
        panelTarget = WindowService.Foreground;
        foregroundEvents = new(3, 3, (_, window) =>
        {
            if (WindowService.IsApplicationWindow(window))
                panelTarget = window;
        });
        features = new(new FeatureRegistration(WindowLayoutFeature.Id, "Window Layout", "Controls",
            () => new WindowLayoutFeature(hotkeys, () => panelTarget, () => settings, Save)),
            new FeatureRegistration(QuitProtectionFeature.Id, "Quit and Close Protection", "Controls",
                () => new QuitProtectionFeature(input, () => settings, Save)),
            new FeatureRegistration(AppSwitcherFeature.Id, "App Switcher", "Controls",
                () => new AppSwitcherFeature(input, hotkeys, () => settings, Save)),
            new FeatureRegistration(DynamicIslandFeature.Id, "Dynamic Island", "Utilities",
                () => new DynamicIslandFeature(hotkeys, () => settings, Save,
                    ActiveScratchpad, ActiveShelf, ShowSettings, IslandMixer, IslandMonitor, ActiveCapture, ActiveKeepAwake,
                    TogglePanel, ActiveCommandBar, ActiveDisplays, ShowIslandControlSetup, ActiveSound, IslandNetwork, IslandMetric, input), Capability.Camera, Capability.Notifications),
            new FeatureRegistration(SoundFeature.Id, "Volume Mixer", "Sound",
                () => new SoundFeature(hotkeys, () => settings, Save), Capability.Microphone),
            new FeatureRegistration(SystemMonitorFeature.Id, "System Monitor", "System",
                () => new SystemMonitorFeature(() => settings, Save, SetMonitorTray, NotifyMonitor)),
            new FeatureRegistration(InputFeature.Id, "Mouse and Keyboard", "Controls",
                () => new InputFeature(input, hotkeys, () => settings, Save, RefreshPanel)),
            new FeatureRegistration(SnippetsFeature.Id, "Text Snippets", "Utilities",
                () => new SnippetsFeature(input, hotkeys, () => settings, Save, () => panelTarget)),
            new FeatureRegistration(ClipboardFeature.Id, "Clipboard History", "Utilities",
                () => new ClipboardFeature(hotkeys, () => settings, Save, () => panelTarget, ActiveShelf)),
            new FeatureRegistration(ShelfFeature.Id, "Shelf", "Utilities", () => new ShelfFeature(hotkeys, () => settings, Save)),
            new FeatureRegistration(ScratchpadFeature.Id, "Scratchpad", "Utilities", () => new ScratchpadFeature(hotkeys, () => settings, Save)),
            new FeatureRegistration(CleaningModeFeature.Id, "Cleaning Mode", "Utilities", () => new CleaningModeFeature(input)),
            QuickRegistration(QuickSurface.Panel), QuickRegistration(QuickSurface.Radial), QuickRegistration(QuickSurface.Command),
            new FeatureRegistration(CaptureFeature.Id, "Screen Capture", "Utilities",
                () => new CaptureFeature(hotkeys, () => panelTarget, ActiveShelf, input, ShowRecordingSupport), Capability.ScreenCapture, Capability.Microphone),
            new FeatureRegistration(MediaToolsFeature.Id, "Media Tools", "Utilities", () => new MediaToolsFeature()),
            new FeatureRegistration(PackagesFeature.Id, "App Updates and Packages", "Utilities", () => new PackagesFeature()),
            new FeatureRegistration(CleanupFeature.Id, "Cleaner and Uninstaller", "Utilities", () => new CleanupFeature(() => settings, Save)),
            new FeatureRegistration(PortManagerFeature.Id, "Port Manager", "Utilities", () => new PortManagerFeature()),
            new FeatureRegistration(KeepAwakeFeature.Id, "Keep Awake", "Utilities",
                () => new KeepAwakeFeature(hotkeys, () => settings, Save)),
            new FeatureRegistration(DisplaysFeature.Id, "Displays", "Utilities", () => new DisplaysFeature(() => settings, Save, hotkeys)),
            new FeatureRegistration(QuitAppsFeature.Id, "Quit Apps", "Utilities", () => new QuitAppsFeature(hotkeys, () => panelTarget)),
            new FeatureRegistration(ExplorerImageFeature.Id, "File Explorer Image Paste", "Utilities",
                () => new ExplorerImageFeature(hotkeys, () => panelTarget)),
            new FeatureRegistration(DiskImageFeature.Id, "Disk Images", "Utilities", () => new DiskImageFeature()),
            new FeatureRegistration(BluetoothSleepFeature.Id, "Bluetooth on Sleep", "Utilities",
                () => new BluetoothSleepFeature(() => settings, Save)));

        try { settings = store.Load(); }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            settings = new();
            MessageBox.Show(Text("LoadError"), Program.AppName);
        }

        using (var startup = Registry.CurrentUser.OpenSubKey(StartupKey))
            settings = settings with { RunAtStartup = startup?.GetValue(Program.AppName) is string };

        Ffmpeg.Configure(settings.FfmpegPath);
        hotkeys.Configure(settings.Shortcuts, false);
        features.Apply(settings.InstalledFeatures, recoverFailures: true);
        flyout = new()
        {
            Title = Program.AppName,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            Width = 332, MinHeight = 220, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        flyout.SizeChanged += (_, _) =>
        {
            if (flyout.IsVisible) MonitorService.AnchorToTray(flyout, panelAnchor, settings.Compact);
        };
        flyout.Deactivated += (_, _) => flyout.Hide();
        flyout.KeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.Escape)
            {
                flyout.Hide();
                args.Handled = true;
            }
        };
        RefreshPanel();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Text("Settings"), null, (_, _) => ShowSettings());
        menu.Items.Add(Text("Quit"), null, (_, _) => Quit());
        tray = new()
        {
            Text = Program.AppName,
            Icon = System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
                TogglePanel();
        };
        if (!System.IO.File.Exists(store.SettingsPath))
        {
            tray.ShowBalloonTip(5000, Program.AppName, Text("TrayHelp"), Forms.ToolTipIcon.Info);
            Try(() => store.Save(settings));
        }
    }

    private void TogglePanel()
    {
        if (flyout.IsVisible)
        {
            flyout.Hide();
            return;
        }

        var foreground = WindowService.Foreground;
        if (WindowService.IsApplicationWindow(foreground))
            panelTarget = foreground;
        panelAnchor = Forms.Cursor.Position;
        MonitorService.AnchorToTray(flyout, panelAnchor, settings.Compact);
        flyout.Show();
        MonitorService.AnchorToTray(flyout, panelAnchor, settings.Compact);
        flyout.Activate();
        if (panelTabs is { } tabs)
            FocusPanelTab(tabs);
    }

    private void RefreshPanel()
    {
        bool focused = flyout.IsKeyboardFocusWithin;
        var tabs = new TabControl { Style = OverlayHost.ShellStyle("ShellTabs"), BorderThickness = new Thickness(0) };
        var awake = ActiveKeepAwake();
        var displays = settings.IslandBrightnessEnabled ? ActiveDisplays() : null;
        if (awake is not null) AddSection("IslandKeepAwake", "\uE708", () => awake.SettingsView);
        if (displays is not null) AddSection("IslandBrightness", "\uE706", () => displays.SettingsView);
        AddGroup("Sound", "\uE767");
        AddGroup("System", "\uE950");
        if (features.Active(SystemMonitorFeature.Id) is SystemMonitorFeature monitor)
        {
            AddSection("IslandNetwork", "\uE701", () => monitor.NetworkView);
            AddSection("PanelDisk", "\uEDA2", () => monitor.MetricView(IslandMetricKind.Disk));
            AddSection("SystemPower", "\uE83E", () => monitor.MetricView(IslandMetricKind.Power));
        }
        AddGroup("Utilities", "\uE90F");
        AddGroup("Controls", "\uE9E9");
        if (tabs.Items.Count == 0)
            AddSection("Features", "\uE713", () => Button("Features", () => ShowSettingsTab(1)));

        void AddGroup(string name, string glyph)
        {
            var group = features.Catalog.Where(entry => entry.Tab == name)
                .Select(entry => features.Active(entry.Id)).OfType<IFeature>()
                .Where(feature => feature != awake && feature != displays).ToArray();
            if (group.Length == 0) return;
            AddSection(name, glyph, () =>
            {
                var body = new StackPanel();
                foreach (var feature in group)
                    if (feature.SettingsView is { } view) body.Children.Add(view);
                return body;
            });
        }
        void AddSection(string key, string glyph, Func<FrameworkElement> build)
        {
            var label = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 13.5, TextAlignment = TextAlignment.Center };
            var tab = new TabItem { Header = label, ToolTip = Text(key), Tag = key };
            label.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = tab });
            System.Windows.Controls.Primitives.Selector.AddSelectedHandler(tab, (sender, args) =>
            {
                if (args.OriginalSource != sender) return;
                panelSection = key;
                if (tab.Content is not null)
                    return;
                var scroll = new ScrollViewer { Margin = new Thickness(0, 12, 0, 5), Padding = new Thickness(0, 0, 9, 0),
                    Content = build(), Style = OverlayHost.ShellStyle("IslandScrollViewer"),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                if (panelScrollOffsets.TryGetValue(key, out var offset))
                    scroll.ScrollToVerticalOffset(offset);
                scroll.ScrollChanged += (_, change) =>
                {
                    if (ReferenceEquals(change.OriginalSource, scroll) && ReferenceEquals(panelTabs, tabs) &&
                        scroll.IsVisible && change.VerticalChange != 0)
                        panelScrollOffsets[key] = change.VerticalOffset;
                };
                tab.Content = scroll;
            });
            System.Windows.Automation.AutomationProperties.SetName(tab, Text(key));
            tabs.Items.Add(tab);
        }
        tabs.SelectedItem = tabs.Items.Cast<TabItem>().FirstOrDefault(tab => Equals(tab.Tag, panelSection)) ?? tabs.Items[0];
        var header = new TextBlock
        {
            Text = Program.AppName, FontSize = 21, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(5, 3, 0, 12)
        };
        var footer = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 7, 0, 0) };
        var settingsButton = Button("Settings", ShowSettings);
        var quitButton = Button("Quit", Quit);
        foreach (var button in new[] { settingsButton, quitButton })
        {
            button.Style = OverlayHost.ShellStyle("ShellButton");
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(10, 7, 10, 7);
            button.Margin = new Thickness(3, 0, 3, 0);
            footer.Children.Add(button);
        }
        var panel = new DockPanel();
        UtilityUi.ApplyTheme(panel.Resources);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        panel.Children.Add(tabs);
        panelTabs = tabs;
        flyout.Content = new Border
        {
            Background = OverlayHost.ShellBrush("ShellSurface"),
            BorderBrush = OverlayHost.ShellBrush("ShellBorder"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22),
            Padding = new Thickness(12), Child = panel
        };
        if (focused)
            FocusPanelTab(tabs);
    }

    private void FocusPanelTab(TabControl tabs) => _ = flyout.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (flyout.IsActive && ReferenceEquals(panelTabs, tabs) && tabs.SelectedItem is TabItem tab)
            tab.Focus();
    }));

    internal void ShowSettings()
    {
        flyout.Hide();
        if (preferences is not null)
        {
            if (preferences.WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(preferences);
            preferences.Activate();
            return;
        }

        preferences = new()
        {
            Title = Program.AppName + " · " + Text("Settings"), Width = 780, Height = 560,
            Background = OverlayHost.ShellBrush("ShellWindow"), Foreground = OverlayHost.ShellBrush("ShellForeground"),
            MinWidth = 580, MinHeight = 380, UseLayoutRounding = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        preferences.Closed += (_, _) => preferences = null;
        RefreshSettings();
        preferences.Show();
    }

    private void ShowSettingsTab(int index)
    {
        ShowSettings();
        if (preferences?.Content is TabControl tabs)
            tabs.SelectedIndex = index;
    }

    private void ShowIslandControlSetup(string control)
    {
        var id = control switch
        {
            "volume" or "mixer" or "microphone" => SoundFeature.Id, "brightness" => DisplaysFeature.Id,
            "screenshot" or "recording" => CaptureFeature.Id,
            "speedTest" => SystemMonitorFeature.Id,
            "keepAwake" => KeepAwakeFeature.Id, "commandBar" => QuickToolsFeature.Id(QuickSurface.Command),
            "scratchpad" => ScratchpadFeature.Id, _ => string.Empty
        };
        featureSearch = features.Catalog.FirstOrDefault(feature => feature.Id == id)?.Name ?? string.Empty;
        featureFilter = 0;
        ShowSettingsTab(1);
        RefreshSettings();
    }

    private void RefreshSettings()
    {
        if (preferences is null)
            return;

        var previousTabs = preferences.Content as TabControl;
        var selected = previousTabs?.SelectedIndex ?? 0;
        var tabs = new TabControl { Style = OverlayHost.ShellStyle("SettingsTabs"), Margin = new Thickness(16) };
        UtilityUi.ApplyTheme(tabs.Resources);
        var general = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        SettingsCard(general, "SettingsDesktop",
            Checkbox("ShowDynamicIsland", settings.InstalledFeatures.Contains(DynamicIslandFeature.Id),
                enabled => SetFeature(DynamicIslandFeature.Id, enabled)),
            SettingsDetail(Text("DynamicIslandHint"), new Thickness(26, 0, 0, 7)),
            Checkbox("WindowsKeySystemMenu", settings.WindowsKeySystemMenu,
                value => Save(settings with { WindowsKeySystemMenu = value })),
            Checkbox("Compact", settings.Compact, value => Save(settings with { Compact = value })),
            Checkbox("Startup", settings.RunAtStartup, value => Save(settings with { RunAtStartup = value })));
        var folder = Button("OpenSettingsFolder", () =>
        {
            System.IO.Directory.CreateDirectory(SettingsStore.DirectoryPath);
            UtilityUi.ShellOpen(SettingsStore.DirectoryPath);
        });
        SettingsCard(general, "SettingsFiles", ButtonRow(Button("Import", Import), Button("Export", Export), folder));
        var support = SettingsCard(general, "SettingsSupport", SettingsDetail(VersionSummary(), new Thickness(0, 0, 0, 7)),
            ButtonRow(Button("CheckForUpdates", ShowUpdates), Button("RecordingSupportTitle", ShowRecordingSupport),
                Button("CopyVersion", () => Clipboard.SetText(VersionSummary()))));
        if (store.SharedStatus is { } sharedStatus)
            support.Children.Add(SettingsDetail(sharedStatus, new Thickness(0, 6, 0, 0)));
        tabs.Items.Add(new TabItem { Header = Text("General"), Tag = "\uE713", Content = SettingsScroll(general) });

        var hub = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var presets = ButtonRow(
            Button("PresetEssential", () => ApplyPreset(DynamicIslandFeature.Id, SoundFeature.Id, SystemMonitorFeature.Id, KeepAwakeFeature.Id)),
            Button("PresetWindows", () => ApplyPreset(WindowLayoutFeature.Id, AppSwitcherFeature.Id)),
            Button("PresetBattery", () => ApplyPreset(SystemMonitorFeature.Id)));
        presets.Margin = new Thickness(0, 0, 0, 12);
        hub.Children.Add(presets);
        var filters = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var searchFeatures = new TextBox { Style = OverlayHost.ShellStyle("ShellSearch"), Text = featureSearch,
            ToolTip = Text("SearchFeatures"), MinHeight = 33, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(searchFeatures, Text("SearchFeatures"));
        var hint = SettingsDetail(Text("SearchFeatures"), new Thickness(11, 0, 5, 0));
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        var searchBox = new Grid();
        searchBox.Children.Add(searchFeatures);
        searchBox.Children.Add(hint);
        var filterFeatures = new ComboBox { ItemsSource = new[] { Text("AllFeatures"), Text("InstalledFeatures"), Text("AvailableFeatures") },
            SelectedIndex = featureFilter, Margin = new Thickness(8, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(filterFeatures, Text("FeatureAvailability"));
        DockPanel.SetDock(filterFeatures, Dock.Right);
        filters.Children.Add(filterFeatures);
        filters.Children.Add(searchBox);
        hub.Children.Add(filters);
        var rows = new List<(FeatureRegistration Feature, bool Installed, Border Row)>();
        foreach (var entry in features.Catalog)
        {
            var id = entry.Id;
            var installed = settings.InstalledFeatures.Contains(id);
            var row = new DockPanel();
            var button = Button(installed ? "Uninstall" : "Install", () => SetFeature(id, !installed));
            System.Windows.Automation.AutomationProperties.SetName(button, $"{button.Content} · {entry.Name}");
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            if (features.Failed(id))
            {
                var retry = Button("RetryFeature", () =>
                {
                    features.Retry(id);
                    RefreshPanel();
                    RefreshSettings();
                });
                System.Windows.Automation.AutomationProperties.SetName(retry, $"{retry.Content} · {entry.Name}");
                DockPanel.SetDock(retry, Dock.Right);
                row.Children.Add(retry);
            }
            row.Children.Add(new TextBlock { Text = features.Failed(id) ? $"{entry.Name} · {Text("FeatureStartFailed")}" : entry.Name, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) });
            var card = new Border
            {
                Style = OverlayHost.ShellStyle("SettingsCard"), Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 0, 5), Child = row
            };
            hub.Children.Add(card);
            rows.Add((entry, installed, card));
        }
        var noFeatures = new TextBlock { Text = Text(features.Catalog.Count == 0 ? "NoCatalog" : "NoMatchingFeatures") };
        hub.Children.Add(noFeatures);
        void UpdateFeatureRows()
        {
            featureSearch = searchFeatures.Text;
            hint.Visibility = featureSearch.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            featureFilter = filterFeatures.SelectedIndex;
            var matches = 0;
            foreach (var item in rows)
            {
                var shown = FeatureMatches(item.Feature, item.Installed, featureSearch.Trim(), featureFilter);
                item.Row.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                if (shown)
                    matches++;
            }
            noFeatures.Visibility = matches == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        searchFeatures.TextChanged += (_, _) => UpdateFeatureRows();
        filterFeatures.SelectionChanged += (_, _) => UpdateFeatureRows();
        UpdateFeatureRows();
        tabs.Items.Add(new TabItem { Header = Text("Features"), Tag = "\uE71D", Content = SettingsScroll(hub) });

        var permissions = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        AddPermission(permissions, Capability.Microphone, "ms-settings:privacy-microphone");
        AddPermission(permissions, Capability.Camera, "ms-settings:privacy-webcam");
        AddPermission(permissions, Capability.ScreenCapture, null);
        AddPermission(permissions, Capability.Notifications, "ms-settings:privacy-notifications");
        AddPermission(permissions, Capability.Startup, "ms-settings:startupapps");
        AddPermission(permissions, Capability.Elevation, null);
        tabs.Items.Add(new TabItem
        {
            Header = Text("Permissions"), Tag = "\uE72E", Content = SettingsScroll(permissions)
        });
        tabs.Items.Add(new TabItem { Header = Text("Shortcuts"), Tag = "\uE765", Content = ShortcutSettings.Create(hotkeys, () => settings, Save) });
        if (previousTabs is not null && selected >= 0 &&
            previousTabs.Items[selected] is TabItem { Content: ScrollViewer previous } &&
            tabs.Items[selected] is TabItem { Content: ScrollViewer replacement })
        {
            var offset = previous.VerticalOffset;
            replacement.Loaded += RestoreScroll;
            void RestoreScroll(object sender, RoutedEventArgs args)
            {
                replacement.Loaded -= RestoreScroll;
                replacement.ScrollToVerticalOffset(offset);
            }
        }
        tabs.SelectedIndex = selected;
        preferences.Content = tabs;
    }

    private static StackPanel SettingsCard(Panel parent, string titleKey, params UIElement[] elements)
    {
        var contents = new StackPanel();
        contents.Children.Add(new TextBlock
        {
            Text = Text(titleKey), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 9)
        });
        foreach (var element in elements)
            contents.Children.Add(element);
        parent.Children.Add(new Border { Style = OverlayHost.ShellStyle("SettingsCard"), Child = contents });
        return contents;
    }

    private static TextBlock SettingsDetail(string text, Thickness margin) => new()
    {
        Text = text, Foreground = OverlayHost.ShellBrush("ShellMuted"), TextWrapping = TextWrapping.Wrap, Margin = margin
    };

    private static ScrollViewer SettingsScroll(FrameworkElement content) => new()
    {
        Content = content, Style = OverlayHost.ShellStyle("IslandScrollViewer"),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    private static WrapPanel ButtonRow(params Button[] buttons)
    {
        var row = new WrapPanel();
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 2, 6, 4);
            row.Children.Add(button);
        }
        return row;
    }

    private static string VersionSummary() => string.Format(Text("VersionSummary"), AppUpdates.CurrentVersion.ToString(3),
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture, Environment.OSVersion.Version.Build);

    private void ShowRecordingSupport() => UtilityUi.Show(recordingSupport, Text("RecordingSupportTitle"), 460, 290,
        window => RecordingSupport.Create(window, () => settings, Save), value => recordingSupport = value);

    private void ShowUpdates() => UtilityUi.Show(updatesWindow, Text("CheckForUpdates"), 410, 185, window =>
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(UtilityUi.Text(string.Format(Text("InstalledVersion"), AppUpdates.CurrentVersion.ToString(3))));
        var feed = Environment.GetEnvironmentVariable("DAKO_UPDATE_FEED");
        var status = UtilityUi.Text(string.IsNullOrWhiteSpace(feed) ? Text("UpdateFeedMissing") : "");
        panel.Children.Add(status);
        if (string.IsNullOrWhiteSpace(feed))
            return panel;

        Uri? release = null;
        var open = UtilityUi.Button(Text("OpenReleasePage"), () => UtilityUi.ShellOpen(release?.AbsoluteUri ?? ""));
        open.Visibility = Visibility.Collapsed;
        var check = new Button { Content = Text("CheckForUpdates"), HorizontalAlignment = HorizontalAlignment.Left };
        CancellationTokenSource? active = null;
        window.Closed += (_, _) => active?.Cancel();
        check.Click += async (_, _) =>
        {
            using var request = new CancellationTokenSource();
            active = request;
            check.IsEnabled = false;
            open.Visibility = Visibility.Collapsed;
            status.Text = Text("CheckingForUpdates");
            try
            {
                var result = await AppUpdates.Check(feed, request.Token);
                release = result?.Page;
                status.Text = result is { } newer ? string.Format(Text("UpdateAvailable"), newer.Version) : Text("UpToDate");
                open.Visibility = release is null ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = Text("UpdateCheckFailed");
            }
            finally
            {
                active = null;
                check.IsEnabled = true;
            }
        };
        panel.Children.Add(check);
        panel.Children.Add(open);
        return panel;
    }, value => updatesWindow = value);

    internal static bool FeatureMatches(FeatureRegistration feature, bool installed, string query, int filter) =>
        (filter == 1 ? installed : filter != 2 || !installed) &&
        (feature.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
         feature.Tab.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    private void ApplyPreset(params string[] selected)
    {
        if (MessageBox.Show(preferences!, Text("PresetPrompt"), Program.AppName,
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            Save(settings with { InstalledFeatures = new System.Collections.Generic.HashSet<string>(selected, StringComparer.Ordinal) });
    }

    private void SetFeature(string id, bool enabled)
    {
        var installed = new System.Collections.Generic.HashSet<string>(settings.InstalledFeatures, StringComparer.Ordinal);
        if (enabled)
            installed.Add(id);
        else
            installed.Remove(id);
        Save(settings with { InstalledFeatures = installed });
    }

    private void AddPermission(StackPanel panel, Capability capability, string? settingsUri)
    {
        var key = capability.ToString();
        var inUse = System.Linq.Enumerable.Any(features.Catalog, entry =>
            features.Active(entry.Id) is not null && Array.IndexOf(entry.RequiredCapabilities, capability) >= 0);
        var detail = Text(key + "Detail");
        if (!inUse && capability != Capability.Startup)
            detail += " " + Text("Unused");
        var card = SettingsCard(panel, key, SettingsDetail(detail, new Thickness(0)));
        if (settingsUri is not null)
        {
            var button = Button("OpenSettings", () => Process.Start(new ProcessStartInfo(settingsUri)
            {
                UseShellExecute = true
            }));
            button.Margin = new Thickness(0, 9, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(button, $"{button.Content} · {Text(key)}");
            card.Children.Add(button);
        }
    }

    private void Save(AppSettings next)
    {
        var previous = settings;
        Try(() =>
        {
            _ = store.LocalSettingsFor(next);
            try
            {
                settings = next;
                Ffmpeg.Configure(next.FfmpegPath);
                hotkeys.Configure(next.Shortcuts, true);
                features.Apply(next.InstalledFeatures);
                if (previous.RunAtStartup != next.RunAtStartup)
                    SetStartup(next.RunAtStartup);
                store.Save(next);
            }
            catch
            {
                settings = previous;
                Ffmpeg.Configure(previous.FfmpegPath);
                try
                {
                    hotkeys.Configure(previous.Shortcuts, false);
                    features.Apply(previous.InstalledFeatures);
                }
                catch (Exception error) { SettingsStore.Log(error); }
                if (previous.RunAtStartup != next.RunAtStartup)
                {
                    try { SetStartup(previous.RunAtStartup); }
                    catch (Exception error) { SettingsStore.Log(error); }
                }
                throw;
            }
        });
        if (flyout.IsVisible) MonitorService.AnchorToTray(flyout, panelAnchor, settings.Compact);
        RefreshPanel();
        RefreshSettings();
    }

    internal static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupKey);
        if (enabled)
            key.SetValue(Program.AppName, "\"" + Environment.ProcessPath + "\"");
        else
            key.DeleteValue(Program.AppName, throwOnMissingValue: false);
    }

    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog(preferences) == true)
            Try(() => Save(store.ApplyShared(SettingsStore.Read(dialog.FileName))));
    }

    private void Export()
    {
        var dialog = new SaveFileDialog { FileName = "Dako-settings.json", Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog(preferences) == true)
            Try(() => store.Export(dialog.FileName, settings));
    }

    private static Button Button(string key, Action action)
    {
        var button = new Button
        {
            Content = Text(key), Padding = new Thickness(10, 3, 10, 3),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 4),
        };
        button.Click += (_, _) => Try(action);
        return button;
    }

    private static CheckBox Checkbox(string key, bool enabled, Action<bool> change)
    {
        var box = new CheckBox { Content = Text(key), IsChecked = enabled, Margin = new Thickness(0, 0, 0, 10) };
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            MessageBox.Show(error.Message, Program.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private ShelfFeature? ActiveShelf() => features.Active(ShelfFeature.Id) as ShelfFeature;

    private ScratchpadFeature? ActiveScratchpad() => features.Active(ScratchpadFeature.Id) as ScratchpadFeature;
    private CaptureFeature? ActiveCapture() => features.Active(CaptureFeature.Id) as CaptureFeature;
    private KeepAwakeFeature? ActiveKeepAwake() => features.Active(KeepAwakeFeature.Id) as KeepAwakeFeature;
    private QuickToolsFeature? ActiveCommandBar() => features.Active(QuickToolsFeature.Id(QuickSurface.Command)) as QuickToolsFeature;
    private DisplaysFeature? ActiveDisplays() => features.Active(DisplaysFeature.Id) as DisplaysFeature;
    private SoundFeature? ActiveSound() => features.Active(SoundFeature.Id) as SoundFeature;
    private FrameworkElement? IslandMixer() => features.Active(SoundFeature.Id)?.SettingsView;
    private FrameworkElement? IslandMonitor() => (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.IslandView(
        metric => (features.Active(DynamicIslandFeature.Id) as DynamicIslandFeature)?.ShowMetric(metric));
    private FrameworkElement? IslandNetwork() => (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.NetworkView;
    private FrameworkElement? IslandMetric(IslandMetricKind kind) => (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.MetricView(kind);

    private FeatureRegistration QuickRegistration(QuickSurface surface) => new(QuickToolsFeature.Id(surface), QuickToolsFeature.Title(surface), "Utilities",
        () => new QuickToolsFeature(surface, hotkeys, () => settings, Save,
            () => features.Active(ClipboardFeature.Id) as ClipboardFeature, AvailableQuickTools, () => panelTarget));

    private System.Collections.Generic.IReadOnlyList<QuickAction> AvailableQuickTools()
    {
        var tools = new System.Collections.Generic.List<QuickAction>();
        if (features.Active(ClipboardFeature.Id) is ClipboardFeature clipboard)
            tools.Add(new("Clipboard History", clipboard.Open));
        if (features.Active(ShelfFeature.Id) is ShelfFeature shelf)
            tools.Add(new("Shelf", shelf.Open));
        if (features.Active(ScratchpadFeature.Id) is ScratchpadFeature scratchpad)
            tools.Add(new("Scratchpad", scratchpad.Open));
        if (features.Active(CleaningModeFeature.Id) is CleaningModeFeature cleaning)
            tools.Add(new("Cleaning Mode", cleaning.Open));
        if (features.Active(CaptureFeature.Id) is CaptureFeature capture)
            tools.Add(new("Screen Capture", capture.Open));
        if (features.Active(MediaToolsFeature.Id) is MediaToolsFeature media)
            tools.Add(new("Media Tools", media.Open));
        if (features.Active(PackagesFeature.Id) is PackagesFeature packages)
            tools.Add(new("App Updates and Packages", packages.Open));
        if (features.Active(CleanupFeature.Id) is CleanupFeature cleaner)
            tools.Add(new("Cleaner and Uninstaller", cleaner.Open));
        if (features.Active(PortManagerFeature.Id) is PortManagerFeature ports)
            tools.Add(new("Port Manager", ports.Open));
        if (features.Active(KeepAwakeFeature.Id) is KeepAwakeFeature awake)
            tools.Add(new("Keep Awake", awake.Open));
        if (features.Active(DisplaysFeature.Id) is DisplaysFeature displays)
            tools.Add(new("Displays", displays.Open));
        if (features.Active(QuitAppsFeature.Id) is QuitAppsFeature quitApps)
            tools.Add(new("Quit Apps", quitApps.Open));
        if (features.Active(DiskImageFeature.Id) is DiskImageFeature diskImages)
            tools.Add(new("Disk Images", diskImages.Open));
        foreach (var surface in Enum.GetValues<QuickSurface>())
            if (features.Active(QuickToolsFeature.Id(surface)) is QuickToolsFeature launcher)
                tools.Add(new(QuickToolsFeature.Title(surface), launcher.Open));
        return tools;
    }

    private void SetMonitorTray(System.Drawing.Icon? icon, string message)
    {
        if (tray is null)
            return;
        tray.Icon = icon ?? System.Drawing.SystemIcons.Application;
        tray.Text = message;
    }

    private void NotifyMonitor(string message) =>
        tray?.ShowBalloonTip(5000, "System Monitor", message, Forms.ToolTipIcon.Info);

    internal void Quit()
    {
        try { Dispose(); }
        finally { Application.Current.Shutdown(); }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        recordingSupport?.Close();
        features.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        foregroundEvents.Dispose();
        input.Dispose();
        hotkeys.Dispose();
    }
}
