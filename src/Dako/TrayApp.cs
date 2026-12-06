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
using Dako.Icons;
using Dako.Material;
using Dako.MenuPanel;
using Dako.Controls;

using Microsoft.Win32;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed class TrayApp : IDisposable
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly SettingsStore store = new();
    private readonly SettingsService settingsService;
    private readonly FeatureRegistry features;
    private IntPtr panelTarget;
    private readonly IDisposable foregroundEvents;
    private readonly HotkeyService hotkeys = new();
    private readonly InputHookService input = new();
    private readonly Forms.NotifyIcon tray;
    private Window? flyout;
    private bool panelDirty = true;
    private bool settingsDirty;
    private DesktopSettingsModel? desktopSettings;
    private bool needsFirstRun;
    private Window? firstRun;
    private Window? whatsNew;
    private System.Drawing.Point panelAnchor;
    private string? panelSection;
    private TrayPanelView? panelView;
    private readonly Dictionary<string, double> panelScrollOffsets = new(StringComparer.Ordinal);
    private AppSettings settings = new();
    private Window? preferences;
    private Window? featureOptions;
    private ScrollViewer? featureOptionsBody;
    private string? featureOptionsId;
    private Window? updatesWindow;
    private Window? recordingSupport;
    private string featureSearch = "";
    private int featureFilter;
    private bool disposed;
    private Exception? pendingSaveError;

    internal TrayApp()
    {
        var dispatcher = Application.Current.Dispatcher;
        settingsService = new SettingsService(store, error =>
        {
            Interlocked.Exchange(ref pendingSaveError, error);
            dispatcher.InvokeAsync(ShowSaveError, DispatcherPriority.Background);
        });
        panelTarget = WindowService.Foreground;
        foregroundEvents = WindowCatalog.WatchForeground(window =>
        {
            if (WindowService.IsApplicationWindow(window))
                panelTarget = window;
        });
        features = new(new FeatureRegistration(WindowLayoutFeature.Id, Text("FeatureWindowLayout"), "Controls",
            () => new WindowLayoutFeature(hotkeys, () => panelTarget, () => settings, Save)),
            new FeatureRegistration(QuitProtectionFeature.Id, Text("FeatureQuitProtection"), "Controls",
                () => new QuitProtectionFeature(input, () => settings, Save)),
            new FeatureRegistration(AppSwitcherFeature.Id, Text("FirstRunSwitcher"), "Controls",
                () => new AppSwitcherFeature(input, hotkeys, () => settings, Save)),
            new FeatureRegistration(DynamicIslandFeature.Id, Text("SettingsIsland"), "Utilities",
                () => new DynamicIslandFeature(hotkeys, () => settings, Save,
                    ActiveScratchpad, ActiveShelf, ShowSettings, IslandMixer, IslandMonitor, ActiveCapture, ActiveKeepAwake,
                    TogglePanel, ActiveCommandBar, ActiveDisplays, ShowIslandControlSetup, ActiveSound, IslandNetwork, IslandMetric, input, notificationMonitor: NotificationMonitor), Capability.Camera, Capability.Notifications),
            new FeatureRegistration(SoundFeature.Id, Text("FeatureMixer"), "Sound",
                () => new SoundFeature(hotkeys, () => settings, Save), Capability.Microphone),
            new FeatureRegistration(SystemMonitorFeature.Id, Text("FeatureSystemMonitor"), "System",
                () => new SystemMonitorFeature(() => settings, Save, SetMonitorTray, NotifyMonitor)),
            new FeatureRegistration(ConnectedDevicesFeature.Id, Text("DevicesTitle"), "System",
                () => new ConnectedDevicesFeature(() => settings, Save, message =>
                    tray?.ShowBalloonTip(5000, Text("DevicesTitle"), message, Forms.ToolTipIcon.Info))),
            new FeatureRegistration(AutoQuitFeature.Id, Text("AutoQuitTitle"), "Utilities",
                () => new AutoQuitFeature(() => settings, Save)),
            new FeatureRegistration(InputFeature.Id, Text("FeatureInput"), "Controls",
                () => new InputFeature(input, hotkeys, () => settings, Save, RefreshPanel)),
            new FeatureRegistration(SnippetsFeature.Id, Text("FeatureSnippets"), "Utilities",
                () => new SnippetsFeature(input, hotkeys, () => settings, Save, () => panelTarget)),
            new FeatureRegistration(ClipboardFeature.Id, Text("FirstRunClipboard"), "Utilities",
                () => new ClipboardFeature(hotkeys, () => settings, Save, () => panelTarget, ActiveShelf)),
            new FeatureRegistration(ShelfFeature.Id, Text("FeatureShelf"), "Utilities", () => new ShelfFeature(hotkeys, () => settings, Save)),
            new FeatureRegistration(ScratchpadFeature.Id, Text("FeatureScratchpad"), "Utilities", () => new ScratchpadFeature(hotkeys, () => settings, Save)),
            new FeatureRegistration(CleaningModeFeature.Id, Text("FeatureCleaningMode"), "Utilities", () => new CleaningModeFeature(input)),
            QuickRegistration(QuickSurface.Panel), QuickRegistration(QuickSurface.Radial), QuickRegistration(QuickSurface.Command),
            new FeatureRegistration(CaptureFeature.Id, Text("FirstRunCapture"), "Utilities",
                () => new CaptureFeature(hotkeys, () => panelTarget, ActiveShelf, input, ShowRecordingSupport,
                    IslandShowsRecording),
                Capability.ScreenCapture, Capability.Microphone),
            new FeatureRegistration(MediaToolsFeature.Id, Text("FeatureMediaTools"), "Utilities", () => new MediaToolsFeature()),
            new FeatureRegistration(PackagesFeature.Id, Text("FeaturePackages"), "Utilities", () => new PackagesFeature()),
            new FeatureRegistration(CleanupFeature.Id, Text("FeatureCleaner"), "Utilities", () => new CleanupFeature(() => settings, Save)),
            new FeatureRegistration(PortManagerFeature.Id, Text("FeaturePorts"), "Utilities", () => new PortManagerFeature()),
            new FeatureRegistration(KeepAwakeFeature.Id, Text("FeatureKeepAwake"), "Utilities",
                () => new KeepAwakeFeature(hotkeys, () => settings, Save)),
            new FeatureRegistration(DisplaysFeature.Id, Text("FeatureDisplays"), "Utilities", () => new DisplaysFeature(() => settings, Save, hotkeys)),
            new FeatureRegistration(QuitAppsFeature.Id, Text("FeatureQuitApps"), "Utilities", () => new QuitAppsFeature(hotkeys, () => panelTarget)),
            new FeatureRegistration(ExplorerImageFeature.Id, Text("FeatureExplorerPaste"), "Utilities",
                () => new ExplorerImageFeature(hotkeys, () => panelTarget)),
            new FeatureRegistration(DiskImageFeature.Id, Text("FeatureDiskImages"), "Utilities", () => new DiskImageFeature()),
            new FeatureRegistration(BluetoothSleepFeature.Id, Text("FeatureBluetoothSleep"), "Utilities",
                () => new BluetoothSleepFeature(() => settings, Save)));

        LevelHud.TryIsland = (kind, value) => (features.Active(DynamicIslandFeature.Id) as DynamicIslandFeature)?.ShowLevel(kind, value) == true;
        DakoDialogs.ToastAnchor = () => (features.Active(DynamicIslandFeature.Id) as DynamicIslandFeature)?.NoticeAnchor ?? flyout;
        try
        {
            settings = store.Load();
            if (store.CanRestoreContentBackup)
            {
                Application.Current.Dispatcher.InvokeAsync(async () =>
                {
                    if (await DakoDialogs.Confirm(null, Text("ContentRestoreBackup"), Program.AppName) && !disposed)
                        Try(() => Save(store.RestoreContentBackup(), refreshAll: true));
                });
            }
            else if (store.ContentLoadError is not null)
                Application.Current.Dispatcher.InvokeAsync(() => DakoDialogs.Show(Text("ContentLoadError"), Program.AppName));
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            settings = new();
            MessageBox.Show(Text("LoadError"), Program.AppName);
        }

        using (var startup = Registry.CurrentUser.OpenSubKey(StartupKey))
            settings = settings with { RunAtStartup = startup?.GetValue(Program.AppName) is string };
        needsFirstRun = (!System.IO.File.Exists(store.SettingsPath) && store.SharedStatus is null) ||
            !settings.FirstRunCompleted && settings.SetupDraft is { Rerun: false };
        if (needsFirstRun)
            settings = settings with { InstalledFeatures = new(StringComparer.Ordinal) };

        Material.GlassHost.RoundedGlass = settings.RoundedGlass;
        Theme.ThemeService.UseBlueAccent = settings.UseBlueAccent;
        Theme.Environment.SetMotion(settings.MotionLevel);
        Ffmpeg.Configure(settings.FfmpegPath);
        hotkeys.Configure(settings.Shortcuts, false);
        features.Apply(settings.InstalledFeatures, recoverFailures: true);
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
        if (needsFirstRun || settings.SetupDraft?.Rerun == true)
            Application.Current.Dispatcher.InvokeAsync(ShowFirstRun, DispatcherPriority.ApplicationIdle);
        else if (!System.IO.File.Exists(store.SettingsPath))
        {
            tray.ShowBalloonTip(5000, Program.AppName, Text("TrayHelp"), Forms.ToolTipIcon.Info);
            Try(() => settingsService.Queue(store.LocalSettingsFor(settings)));
        }
        else if (SettingsStore.TestProfile is null)
            Application.Current.Dispatcher.InvokeAsync(() => ShowWhatsNew(false), DispatcherPriority.ApplicationIdle);
    }

    private Window CreateFlyout()
    {
        var window = new Window
        {
            Title = Program.AppName,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Width = 332, MinHeight = 220, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 20);
        window.SizeChanged += (_, _) =>
        {
            if (window.IsVisible) AnchorPanel();
        };
        window.Deactivated += (_, _) => window.Hide();
        window.KeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.Escape)
            {
                window.Hide();
                args.Handled = true;
            }
        };
        return window;
    }

    private void TogglePanel()
    {
        var host = flyout ??= CreateFlyout();
        if (host.IsVisible)
        {
            flyout?.Hide();
            return;
        }

        var foreground = WindowService.Foreground;
        if (WindowService.IsApplicationWindow(foreground))
            panelTarget = foreground;
        panelAnchor = Forms.Cursor.Position;
        if (panelDirty)
            RefreshPanel();
        AnchorPanel();
        host.Show();
        AnchorPanel();
        host.Activate();
        if (panelView is { } panel)
        {
            panel.AnimateIn();
            FocusPanelSelection(panel);
        }
    }


    private void RefreshPanel()
    {
        panelDirty = true;
        if (flyout is not { } host)
            return;
        panelDirty = false;
        bool focused = host.IsKeyboardFocusWithin;
        var pages = new List<TrayPanelPage>();
        var utilities = features.Catalog
            .Where(entry => entry.Tab == "Utilities" && entry.Id is not (DynamicIslandFeature.Id or KeepAwakeFeature.Id or DisplaysFeature.Id))
            .Where(entry => features.Active(entry.Id) is not null)
            .ToArray();
        if (utilities.Length > 0)
            pages.Add(new("Utilities", Text("Utilities"), Icon.Apps, () =>
                TrayPanelView.Section(Text("Utilities"), Icon.Apps, PanelFeatures(utilities))));
        if (features.Active(SystemMonitorFeature.Id) is SystemMonitorFeature monitor)
            pages.Add(new("Monitor", Text("System"), Icon.Display, () => PanelMonitor(monitor)));

        pages.Add(new("Controls", Text("Controls"), Icon.Tools, () =>
        {
            var awake = ActiveKeepAwake();
            var displays = settings.IslandBrightnessEnabled ? ActiveDisplays() : null;
            var audio = ActiveSound()?.PanelAudio;
            var controls = features.Catalog.Where(entry => entry.Tab == "Controls" && features.Active(entry.Id) is not null).ToArray();
            return TrayPanelView.OrderedCards(
            [
                new(KeepAwakeFeature.Id, Text("IslandKeepAwake"), Icon.Clock,
                    awake is null ? null : () => TrayPanelSections.Awake(awake, () => settings)),
                new(DisplaysFeature.Id, Text("IslandBrightness"), Icon.Brightness,
                    displays is null ? null : () => TrayPanelSections.Brightness(displays)),
                new(SoundFeature.Id, Text("IslandMixer"), Icon.Sound,
                    audio is null ? null : () => TrayPanelSections.Mixer(audio, input, () => ShowFeatureSettings(SoundFeature.Id))),
                new("feature-controls", Text("Controls"), Icon.Layout,
                    controls.Length == 0 ? null : () => PanelFeatures(controls)),
                new("quick-toggles", Text("TrayQuickToggles"), Icon.Settings, TrayPanelSections.Toggles),
                new("wallpaper", Text("PanelWallpaper"), Icon.Display, TrayWallpaper.Create)
            ], settings.TrayPanelCardOrder, input, order => Save(settings with { TrayPanelCardOrder = order }));
        }));

        var panel = new TrayPanelView(pages, panelSection, selected => panelSection = selected,
            panelScrollOffsets, ShowSettings, Quit);
        panelView = panel;
        host.Content = panel;
        if (host.IsVisible) AnchorPanel();
        if (focused) FocusPanelSelection(panel);
    }

    private void AnchorPanel()
    {
        if (flyout is not { } host)
            return;
        host.Width = settings.Compact ? 296 : 332;
        MonitorService.AnchorToTray(host, panelAnchor, settings.Compact);
        if (panelView is { } panel)
        {
            var work = Forms.Screen.FromPoint(panelAnchor).WorkingArea;
            panel.MaxHeight = work.Height / VisualTreeHelper.GetDpi(host).DpiScaleY * .80;
        }
    }

    private void FocusPanelSelection(TrayPanelView panel) => _ = flyout?.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (flyout?.IsActive == true && ReferenceEquals(panelView, panel)) panel.FocusSelection();
    }));

    private FrameworkElement PanelMonitor(SystemMonitorFeature monitor)
    {
        var page = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var overview = new StackPanel();
        var metrics = monitor.TrayOverview(kind =>
        {
            var detail = new StackPanel();
            detail.Children.Add(TrayPanelSections.Button(Text("IslandMetricBack"), () => page.Content = overview));
            detail.Children.Add(monitor.MetricView(kind));
            page.Content = detail;
        });
        overview.Children.Add(metrics);
        overview.Children.Add(TrayPanelSections.Button(Text("TrayMonitorOptions"), () => ShowFeatureSettings(SystemMonitorFeature.Id)));
        page.Content = overview;
        return TrayPanelView.Section(Text("System"), Icon.Display, page);
    }

    private FrameworkElement PanelFeatures(IEnumerable<FeatureRegistration> entries)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
        foreach (var entry in entries)
        {
            var feature = features.Active(entry.Id);
            Action open = feature switch
            {
                CaptureFeature capture => capture.Open,
                MediaToolsFeature media => media.Open,
                DiskImageFeature disks => disks.Open,
                ClipboardFeature clipboard => clipboard.Open,
                ScratchpadFeature scratchpad => scratchpad.Open,
                PortManagerFeature ports => ports.Open,
                CleanupFeature cleaner => cleaner.Open,
                PackagesFeature packages => packages.Open,
                CleaningModeFeature cleaning => cleaning.Open,
                QuitAppsFeature quitApps => quitApps.Open,
                ShelfFeature shelf => shelf.Open,
                QuickToolsFeature quick => quick.Open,
                _ => () => ShowFeatureSettings(entry.Id)
            };
            var (title, icon) = feature switch
            {
                CaptureFeature => ("Capture", Icon.Capture),
                MediaToolsFeature => ("Media Tools", Icon.Video),
                DiskImageFeature => ("Disk Images", Icon.Folder),
                ClipboardFeature => ("Clipboard", Icon.Clipboard),
                SnippetsFeature => ("Snippets", Icon.File),
                ScratchpadFeature => ("Scratchpad", Icon.File),
                PortManagerFeature => ("Ports", Icon.Network),
                CleanupFeature => ("Cleaner", Icon.Tools),
                InputFeature => ("Input", Icon.Keyboard),
                WindowLayoutFeature => ("Windows", Icon.Layout),
                _ => (entry.Name, Icon.Apps)
            };
            var tile = TrayPanelSections.Tile(title, icon, () => Try(open));
            tile.ToolTip = entry.Name;
            grid.Children.Add(tile);
        }
        return grid;
    }

    private void ShowFeatureSettings(string id)
    {
        if (featureOptionsId == id && featureOptions is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(existing);
            existing.Activate();
            return;
        }

        if (features.Active(id)?.SettingsView is { } view)
        {
            flyout?.Hide();
            featureOptions?.Close();
            var body = new ScrollViewer
            {
                Content = view, Padding = new Thickness(14),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            body.SetResourceReference(FrameworkElement.StyleProperty, "Surface.ScrollViewer");
            var title = features.Catalog.First(entry => entry.Id == id).Name;
            UtilityUi.Show(null, title, 460, 470, _ => SettingsFrame.FeatureBody(body), window =>
            {
                featureOptions = window;
                featureOptionsId = window is null ? null : id;
                featureOptionsBody = window is null ? null : body;
            }, showInTaskbar: id == SnippetsFeature.Id);
            return;
        }

        featureSearch = features.Catalog.FirstOrDefault(feature => feature.Id == id)?.Name ?? string.Empty;
        featureFilter = 0;
        ShowSettingsTab(1);
        RefreshSettings();
    }

    private void RefreshFeatureOptions()
    {
        if (featureOptionsId is not { } id || featureOptionsBody is not { } body)
            return;
        if (features.Active(id)?.SettingsView is { } view)
            body.Content = view;
        else
            featureOptions?.Close();
    }

    internal void ShowSettings()
    {
        if (needsFirstRun)
        {
            ShowFirstRun();
            return;
        }
        flyout?.Hide();
        if (preferences is not null)
        {
            if (preferences.WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(preferences);
            if (settingsDirty)
                RefreshSettings();
            preferences.Activate();
            return;
        }

        preferences = new()
        {
            Title = Program.AppName + " · " + Text("Settings"), Width = 880, Height = 620,
            Background = OverlayHost.ShellBrush("ShellWindow"), Foreground = OverlayHost.ShellBrush("ShellForeground"),
            MinWidth = 720, MinHeight = 520, UseLayoutRounding = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        preferences.Content = new SettingsFrame(preferences);
        preferences.Closed += (_, _) => { preferences = null; desktopSettings = null; };
        RefreshSettings();
        preferences.Show();
    }

    private void ShowFirstRun()
    {
        bool rerun = settings.SetupDraft?.Rerun == true;
        if ((!needsFirstRun && !rerun) || disposed)
            return;
        UtilityUi.Show(firstRun, Text("FirstRunWelcome"), 560, 574, _ => new FirstRunView((selected, motion) =>
        {
            if (rerun)
                selected.UnionWith(settings.InstalledFeatures.Except(FirstRunView.ManagedFeatures, StringComparer.Ordinal));
            Save(settings with { InstalledFeatures = selected, FirstRunCompleted = true, SetupDraft = null, MotionLevel = motion,
                WindowsKeySystemMenu = rerun && settings.WindowsKeySystemMenu,
                SwitcherTakeover = rerun && settings.SwitcherTakeover }, refreshAll: true);
            if (settings.FirstRunCompleted && settings.SetupDraft is null)
            {
                needsFirstRun = false;
                firstRun?.Close();
                if (SettingsStore.TestProfile is null)
                    Application.Current.Dispatcher.InvokeAsync(() => ShowWhatsNew(false), DispatcherPriority.ApplicationIdle);
            }
        }, settings.SetupDraft, draft => Save(settings with { SetupDraft = draft, SetupLanguage = draft.Language })),
            window =>
            {
                firstRun = window;
                if (window is not null) PermissionGuide.SuppressDuringSetup(window);
            }, showInTaskbar: true);
    }

    private void StartSetupAgain()
    {
        if (needsFirstRun)
        {
            ShowFirstRun();
            return;
        }
        if (settings.SetupDraft?.Rerun != true)
            Save(settings with { SetupDraft = new FirstRunDraft(0,
                settings.InstalledFeatures.Intersect(FirstRunView.ManagedFeatures, StringComparer.Ordinal).ToArray(),
                settings.MotionLevel, Rerun: true, Language: settings.SetupLanguage) });
        ShowFirstRun();
    }

    private void ShowWhatsNew(bool requested)
    {
        var version = AppUpdates.CurrentVersion.ToString(3);
        if (disposed || (!requested && (firstRun is not null || settings.LastWhatsNewVersion == version))) return;
        var window = UtilityUi.Show(whatsNew, Text("WhatsNewTitle"), 470, 320, owner =>
        {
            var panel = new StackPanel { Margin = new Thickness(14) };
            panel.Children.Add(UtilityUi.Text(string.Format(Text("TopBarAppVersion"), version), 17));
            panel.Children.Add(UtilityUi.Text(Text("WhatsNewMotion")));
            panel.Children.Add(UtilityUi.Text(Text("WhatsNewCapture")));
            panel.Children.Add(UtilityUi.Text(Text("WhatsNewTools")));
            panel.Children.Add(SettingsSchema.Command(Text("WindowCaptionClose"), owner.Close));
            return panel;
        }, value => whatsNew = value);
        if (window.IsVisible && settings.LastWhatsNewVersion != version)
            Save(settings with { LastWhatsNewVersion = version });
    }

    private void ShowSettingsTab(int index)
    {
        ShowSettings();
        if (preferences?.Content is SettingsFrame { Tabs: { } tabs })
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
        settingsDirty = false;

        if (preferences.Content is not SettingsFrame frame) return;
        var previousTabs = frame.Tabs;
        var selected = previousTabs?.SelectedIndex ?? 0;
        var tabs = new TabControl();
        UtilityUi.ApplyTheme(tabs.Resources);
        var general = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var folder = Button("OpenSettingsFolder", () =>
        {
            System.IO.Directory.CreateDirectory(SettingsStore.DirectoryPath);
            UtilityUi.ShellOpen(SettingsStore.DirectoryPath);
        });
        SettingsCard(general, "SettingsFiles", ButtonRow(Button("Import", Import), Button("Export", Export), folder));
        var support = SettingsCard(general, "SettingsSupport", SettingsDetail(VersionSummary(), new Thickness(0, 0, 0, 7)),
            ButtonRow(Button("CheckForUpdates", ShowUpdates), Button("RecordingSupportTitle", ShowRecordingSupport),
                Button("CopyVersion", () => Clipboard.SetText(VersionSummary())), Button("FirstRunRerun", StartSetupAgain),
                Button("WhatsNewTitle", () => ShowWhatsNew(true))));
        if (store.SharedStatus is { } sharedStatus)
            support.Children.Add(SettingsDetail(sharedStatus, new Thickness(0, 6, 0, 0)));
        tabs.Items.Add(new TabItem { Header = Text("General"), Tag = "\uE713", Content = SettingsScroll(general) });

        var hub = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var presets = new SegmentedControl
        {
            ItemsSource = new[] { Text("PresetEssential"), Text("PresetWindows"), Text("PresetBattery") }, Height = 30,
            Margin = new Thickness(0, 0, 0, 12)
        };
        presets.SelectionChanged += (_, _) =>
        {
            switch (presets.SelectedIndex)
            {
                case 0: ApplyPreset(DynamicIslandFeature.Id, SoundFeature.Id, SystemMonitorFeature.Id, KeepAwakeFeature.Id); break;
                case 1: ApplyPreset(WindowLayoutFeature.Id, AppSwitcherFeature.Id); break;
                case 2: ApplyPreset(SystemMonitorFeature.Id); break;
            }
        };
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
            var button = new Toggle { IsChecked = installed, VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => SetFeature(id, button.IsChecked == true);
            System.Windows.Automation.AutomationProperties.SetName(button, entry.Name);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            if (features.Active(id) is not null)
            {
                var options = Button("FeatureOptions", () => ShowFeatureSettings(id));
                System.Windows.Automation.AutomationProperties.SetName(options, string.Format(Text("FeatureOptionsFor"), entry.Name));
                DockPanel.SetDock(options, Dock.Right);
                row.Children.Add(options);
            }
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
            var summary = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock
            {
                Text = features.Failed(id) ? $"{entry.Name} · {Text("FeatureStartFailed")}" : entry.Name,
            };
            label.SetResourceReference(FrameworkElement.StyleProperty, "Type.BodyStrong");
            summary.Children.Add(label);
            var behavior = Text(entry.HasBackgroundActivity ? "FeatureUsesBackground" : "FeatureRunsOnDemand");
            if (entry.RequiredCapabilities.Length > 0)
                behavior += "\n" + string.Format(Text("FeaturePermissionList"),
                    string.Join(", ", entry.RequiredCapabilities.Select(item => Text(item.ToString()))));
            var details = new TextBlock { Text = behavior };
            details.SetResourceReference(FrameworkElement.StyleProperty, "Type.Caption");
            summary.Children.Add(details);
            row.Children.Add(summary);
            var card = new Border
            {
                Child = row
            };
            card.SetResourceReference(FrameworkElement.StyleProperty, "Surface.Card");
            card.SetResourceReference(FrameworkElement.MarginProperty, "Spacing.After8");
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
        Action[] readPermissions =
        [
            AddPermission(permissions, Capability.Microphone, "ms-settings:privacy-microphone"),
            AddPermission(permissions, Capability.Camera, "ms-settings:privacy-webcam"),
            AddPermission(permissions, Capability.ScreenCapture, null),
            AddPermission(permissions, Capability.Notifications, "ms-settings:privacy-notifications"),
            AddPermission(permissions, Capability.Startup, "ms-settings:startupapps"),
            AddPermission(permissions, Capability.Elevation, null)
        ];
        var settingsWindow = preferences;
        EventHandler refreshOnActivation = (_, _) => RefreshPermissions();
        permissions.Loaded += (_, _) =>
        {
            if (settingsWindow is not null) settingsWindow.Activated += refreshOnActivation;
            PermissionGuide.AccessChanged += RefreshPermissions;
            RefreshPermissions();
        };
        permissions.Unloaded += (_, _) =>
        {
            if (settingsWindow is not null) settingsWindow.Activated -= refreshOnActivation;
            PermissionGuide.AccessChanged -= RefreshPermissions;
        };
        permissions.IsVisibleChanged += (_, _) => RefreshPermissions();
        tabs.Items.Add(new TabItem
        {
            Header = Text("Permissions"), Tag = "\uE72E", Content = SettingsScroll(permissions)
        });
        tabs.Items.Add(new TabItem { Header = Text("Shortcuts"), Tag = "\uE765", Content = ShortcutSettings.Create(hotkeys, () => settings, Save) });
        var desktop = desktopSettings = new DesktopSettingsModel(settings, Save,
            enabled => SetFeature(DynamicIslandFeature.Id, enabled));
        desktop.Apply(settings, features.Active(DynamicIslandFeature.Id) is not null);
        tabs.Items.Add(SettingsFrame.Page(Text("SettingsDesktop"), Icon.Desktop, "Settings.BadgeDesktop",
            SettingsScroll(new DesktopSettingsView(desktop, () => ShowFeatureSettings(DynamicIslandFeature.Id)))));
        if (previousTabs is not null && selected >= 0 && selected < tabs.Items.Count && selected < previousTabs.Items.Count &&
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

        void RefreshPermissions()
        {
            if (!permissions.IsLoaded || !permissions.IsVisible) return;
            foreach (var readPermission in readPermissions) readPermission();
        }
        tabs.SelectedIndex = selected;
        SettingsFrame.Decorate(tabs);
        frame.ShowTabs(tabs);
    }

    private static StackPanel SettingsCard(Panel parent, string titleKey, params UIElement[] elements)
    {
        var contents = new StackPanel();
        var heading = new TextBlock { Text = Text(titleKey) };
        heading.SetResourceReference(FrameworkElement.StyleProperty, "Type.Title");
        heading.SetResourceReference(FrameworkElement.MarginProperty, "Spacing.After8");
        contents.Children.Add(heading);
        foreach (var element in elements)
            contents.Children.Add(element);
        parent.Children.Add(new Border { Style = OverlayHost.ShellStyle("SettingsCard"), Child = contents });
        return contents;
    }

    private static TextBlock SettingsDetail(string text, Thickness margin)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        return label;
    }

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
        var open = (Button)SettingsSchema.Command(Text("OpenReleasePage"), () => UtilityUi.ShellOpen(release?.AbsoluteUri ?? ""));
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

    private async void ApplyPreset(params string[] selected)
    {
        if (await DakoDialogs.Confirm(preferences, Text("PresetPrompt"), Program.AppName) && !disposed)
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

    private Action AddPermission(StackPanel panel, Capability capability, string? settingsUri)
    {
        var key = capability.ToString();
        var usingFeatures = features.Catalog.Where(entry => features.Active(entry.Id) is not null &&
            Array.IndexOf(entry.RequiredCapabilities, capability) >= 0).Select(entry => entry.Name).ToArray();
        bool inUse = usingFeatures.Length > 0;
        var detail = Text(key + "Detail");
        if (inUse) detail += " " + string.Format(Text("PermissionGuideUsedBy"), string.Join(", ", usingFeatures));
        var permission = new DockPanel();
        var dot = new Border { Width = 8, Height = 8,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        dot.SetResourceReference(Border.CornerRadiusProperty, "Radius.Pill");
        dot.SetResourceReference(Border.BackgroundProperty, inUse ? "Warning" : "Label.Tertiary");
        DockPanel.SetDock(dot, Dock.Left);
        permission.Children.Add(dot);
        var description = SettingsDetail(detail, new Thickness(0));
        permission.Children.Add(description);
        var card = SettingsCard(panel, key, permission);
        if (settingsUri is not null)
        {
            var button = Button("OpenSettings", () => PermissionGuide.Open(capability, settingsUri));
            button.Margin = new Thickness(0, 9, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(button, $"{button.Content} · {Text(key)}");
            card.Children.Add(button);
        }
        return () => description.Text = !inUse && PermissionGuide.Granted(capability) == true
            ? detail + " " + Text("PermissionGuideUnusedGrant") : detail;
    }

    private void Save(AppSettings next) => Save(next, refreshAll: false);

    private void Save(AppSettings next, bool refreshAll)
    {
        var previous = settings;
        var changes = new SettingsChanges(previous, next);
        if (!changes.Any)
            return;
        bool applied = false;
        Try(() =>
        {
            var local = store.LocalSettingsFor(next);
            store.ValidateWritePath();
            try
            {
                settings = next;
                ApplySettings(changes);
                if (changes.Has(nameof(AppSettings.RunAtStartup)))
                    SetStartup(next.RunAtStartup);
                settingsService.Queue(local);
                applied = true;
            }
            catch
            {
                settings = previous;
                try
                {
                    ApplySettings(changes);
                    if (changes.Has(nameof(AppSettings.RunAtStartup)))
                        SetStartup(previous.RunAtStartup);
                }
                catch (Exception error) { SettingsStore.Log(error); }
                throw;
            }
        });
        desktopSettings?.Apply(settings, features.Active(DynamicIslandFeature.Id) is not null);
        if (refreshAll || changes.Features || !applied)
        {
            RefreshSettings();
            RefreshFeatureOptions();
        }
        else
            settingsDirty |= preferences?.IsActive != true && changes.Has(nameof(AppSettings.Shortcuts));
        if (refreshAll || changes.Features || changes.Has(nameof(AppSettings.Compact), nameof(AppSettings.TrayPanelCardOrder),
            nameof(AppSettings.IslandBrightnessEnabled)))
        {
            panelDirty = true;
            if (flyout?.IsVisible == true)
                RefreshPanel();
        }
    }

    private void ApplySettings(SettingsChanges changes)
    {
        if (changes.Has(nameof(AppSettings.RoundedGlass)))
            Material.GlassHost.RoundedGlass = settings.RoundedGlass;
        if (changes.Has(nameof(AppSettings.UseBlueAccent)))
            Theme.ThemeService.UseBlueAccent = settings.UseBlueAccent;
        if (changes.Has(nameof(AppSettings.MotionLevel)))
            Theme.Environment.SetMotion(settings.MotionLevel);
        if (changes.Has(nameof(AppSettings.FfmpegPath)))
            Ffmpeg.Configure(settings.FfmpegPath);
        if (changes.Has(nameof(AppSettings.Shortcuts)))
            hotkeys.Configure(settings.Shortcuts, true);
        features.Apply(settings.InstalledFeatures, changes: changes);
    }

    internal static void SetStartup(bool enabled)
    {
        if (SettingsStore.TestProfile is not null)
            return;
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
            Try(() => Save(store.ApplyShared(SettingsStore.Read(dialog.FileName)), refreshAll: true));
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
        var box = new Toggle { Content = new TextBlock { Text = Text(key), TextWrapping = TextWrapping.Wrap }, IsChecked = enabled };
        System.Windows.Automation.AutomationProperties.SetName(box, Text(key));
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(error.Message, Program.AppName);
        }
    }

    private void ShowSaveError()
    {
        if (Interlocked.Exchange(ref pendingSaveError, null) is { } error)
            DakoDialogs.Show(Text("SettingsSaveError") + Environment.NewLine + error.Message, Program.AppName);
    }

    private ShelfFeature? ActiveShelf() => features.Active(ShelfFeature.Id) as ShelfFeature;

    private ScratchpadFeature? ActiveScratchpad() => features.Active(ScratchpadFeature.Id) as ScratchpadFeature;
    private CaptureFeature? ActiveCapture() => features.Active(CaptureFeature.Id) as CaptureFeature;
    private bool IslandShowsRecording() => features.Active(DynamicIslandFeature.Id) is DynamicIslandFeature { ShowsRecordingPresence: true };
    private KeepAwakeFeature? ActiveKeepAwake() => features.Active(KeepAwakeFeature.Id) as KeepAwakeFeature;
    private QuickToolsFeature? ActiveCommandBar() => features.Active(QuickToolsFeature.Id(QuickSurface.Command)) as QuickToolsFeature;
    private DisplaysFeature? ActiveDisplays() => features.Active(DisplaysFeature.Id) as DisplaysFeature;
    private SoundFeature? ActiveSound() => features.Active(SoundFeature.Id) as SoundFeature;
    private FrameworkElement? IslandMixer() => features.Active(SoundFeature.Id)?.SettingsView;
    private FrameworkElement? IslandMonitor() => (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.IslandView(
        metric => (features.Active(DynamicIslandFeature.Id) as DynamicIslandFeature)?.ShowMetric(metric));
    private FrameworkElement? NotificationMonitor() =>
        (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.NotificationOverview();
    private FrameworkElement? IslandNetwork() => (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.NetworkView;
    private FrameworkElement? IslandMetric(IslandMetricKind kind) => (features.Active(SystemMonitorFeature.Id) as SystemMonitorFeature)?.MetricView(kind);

    private FeatureRegistration QuickRegistration(QuickSurface surface) => new(QuickToolsFeature.Id(surface), QuickToolsFeature.Title(surface), "Utilities",
        () => new QuickToolsFeature(surface, hotkeys, () => settings, Save,
            () => features.Active(ClipboardFeature.Id) as ClipboardFeature, AvailableQuickTools, () => panelTarget,
            () => (features.Active(DynamicIslandFeature.Id) as DynamicIslandFeature)?.CommandOpened(),
            () => (features.Active(DynamicIslandFeature.Id) as DynamicIslandFeature)?.SummonOrigin()));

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
        DakoDialogs.ToastAnchor = null;
        LevelHud.TryIsland = null;
        if (disposed)
            return;
        disposed = true;
        firstRun?.Close();
        whatsNew?.Close();
        recordingSupport?.Close();
        featureOptions?.Close();
        features.Dispose();
        settingsService.Dispose();
        ShowSaveError();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        foregroundEvents.Dispose();
        input.Dispose();
        hotkeys.Dispose();
    }
}
