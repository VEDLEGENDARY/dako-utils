using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;
using RadialPath = System.Windows.Shapes.Path;
using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using MediaPlayer = Windows.Media.Playback.MediaPlayer;
using Windows.Storage;

internal static class Program
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Assembly dako = null!;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["composition", var kind, var compositionReady])
        {
            CompositionSpike.Run(kind, compositionReady);
            return;
        }
        if (args is ["windows", var ready])
        {
            FixtureWindows(ready);
            return;
        }
        if (args is ["tile-source", var tileReady])
        {
            TileSource(tileReady);
            return;
        }
        if (args.Length != 4) throw new ArgumentException("Expected Dako.dll, scenario, ready file and profile path.");
        var folder = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            var path = Path.Combine(folder, name.Name + ".dll");
            return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
        };
        dako = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(folder, "Dako.dll"));

        string profile = Path.GetFullPath(args[3]);
        Directory.CreateDirectory(profile);
        Environment.SetEnvironmentVariable("DAKO_TEST_PROFILE", profile);
        Environment.SetEnvironmentVariable("DAKO_SHARED_SETTINGS", null);
        var installed = new List<string> { "dynamic-island", "command-bar", "radial-menu", "app-switcher" };
        if (args[1] == "mixer" || args[1].StartsWith("mixer-samples", StringComparison.Ordinal)) installed.Add("volume-mixer");
        if (args[1].StartsWith("utility-capture-", StringComparison.Ordinal)) installed.Add("screen-capture");
        if (args[1] is "recording-overlays" or "recording-stop" or "recording-overhead") installed.Add("screen-capture");
        if (args[1] != "utility-first-run")
            File.WriteAllText(Path.Combine(profile, "settings.json"), System.Text.Json.JsonSerializer.Serialize(new
            {
                Version = 1, InstalledFeatures = installed, IslandTopBar = false, IslandLiveSpectrum = true,
                IslandShowLiveAgents = false, SwitcherTakeover = false,
                LowerVolumeOnHeadphoneDisconnect = args[1] == "utility-settings-volume-mixer",
                MonitorAlerts = args[1] == "utility-settings-system-monitor",
                Shortcuts = args[1] == "recording-stop"
                    ? new Dictionary<string, object> { ["capture.open"] = new { Modifiers = 7, Key = 0x87 } }
                    : new Dictionary<string, object>(),
                Input = new
                {
                    SmoothScroll = args[1] == "utility-settings-input-controls",
                    FastScrollWhileAlt = args[1] == "utility-settings-input-controls",
                    SideButtons = args[1] == "utility-settings-input-controls",
                    FocusFollowsMouse = args[1] == "utility-settings-input-controls"
                }
            }));
        Type("Program").GetProperty("IslandPreview", Members)!.SetValue(null, args[1] != "recording-overlays");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var scheduler = Create("UiScheduler");
        using var theme = Create("Theme.ThemeService", app);
        using var tray = Create("TrayApp");
        int exit = 0;
        app.Startup += async (_, _) =>
        {
            try { await Run(tray, args[1], args[2], profile); }
            catch (Exception error) { Console.Error.WriteLine(error); exit = 1; }
            finally { app.Shutdown(exit); }
        };
        Environment.ExitCode = app.Run();
    }

    private static async Task RunUtility(object tray, object registry, string id, string ready)
    {
        if (id is not ("cleanup" or "display-controls" or "disk-images" or "media-tools" or
            "package-manager" or "scratchpad" or "file-shelf" or "port-manager" or "quit-apps" or
            "keep-awake" or "clipboard-history" or "cleaning-mode" or "quit-protection" or "screenshot-editor" or
            "command-shortcuts" or "radial-profiles" or "settings-app-switcher" or "settings-clipboard-history" or
            "settings-file-shelf" or "settings-command-bar" or "settings-radial-menu" or "settings-dynamic-island" or
            "settings-auto-quit" or "settings-connected-devices" or "settings-window-layout" or "settings-bluetooth-sleep" or
            "settings-volume-mixer" or "settings-system-monitor" or "settings-input-controls" or "settings-text-snippets" or
            "capture-qr" or "capture-color" or "capture-text" or
            "recording-support" or "updates" or "first-run"))
            throw new ArgumentException("The fixture only opens read-only utility views.");
        if (id == "screenshot-editor")
        {
            var fixture = new Window { Title = "Dako screenshot fixture", Width = 720, Height = 430 };
            var image = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr32, null, new byte[256], 32);
            fixture.Content = (FrameworkElement)Type("ScreenshotEditor").GetMethod("Build", Members)!.Invoke(null,
                new object?[] { fixture, image, (Action<BitmapSource>)(_ => { }), null, null })!;
            fixture.Show();
            await Task.Delay(700);
            File.WriteAllText(ready, fixture.Title);
            await Task.Delay(TimeSpan.FromSeconds(50));
            fixture.Close();
            return;
        }
        if (id is "recording-support" or "updates" or "first-run")
        {
            Call(tray, id == "recording-support" ? "ShowRecordingSupport" : id == "updates" ? "ShowUpdates" : "ShowFirstRun");
            await ExportWindow();
            return;
        }
        if (id.StartsWith("capture-", StringComparison.Ordinal))
        {
            var capture = Call(registry, "Active", "screen-capture") ?? throw new InvalidOperationException("Capture did not start.");
            if (id == "capture-qr") Call(capture, "OpenQrCreator");
            if (id == "capture-color") Call(capture, "ShowColor", BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null,
                new byte[] { 41, 75, 150, 255 }, 4), null!);
            if (id == "capture-text") Call(capture, "ShowText", "Dako text output fixture", "Fixture OCR text");
            await ExportWindow();
            return;
        }
        var catalog = (System.Collections.IEnumerable)registry.GetType().GetProperty("Catalog", Members)!.GetValue(registry)!;
        bool featureSettings = id.StartsWith("settings-", StringComparison.Ordinal);
        string featureId = featureSettings ? id["settings-".Length..] : id == "command-shortcuts" ? "command-bar" : id == "radial-profiles" ? "radial-menu" : id;
        var item = catalog.Cast<object>().Single(entry => (string)entry.GetType().GetProperty("Id", Members)!.GetValue(entry)! == featureId);
        var factory = (Delegate)item.GetType().GetProperty("Create", Members)!.GetValue(item)!;
        using var feature = (IDisposable)factory.DynamicInvoke()!;
        if (featureSettings || id == "quit-protection")
        {
            var content = feature.GetType().GetProperty("SettingsView", Members)!.GetValue(feature);
            var fixture = new Window { Title = $"Dako {id} fixture", Width = 525, Height = featureSettings ? 650 : 560,
                Content = featureSettings ? new ScrollViewer { Content = content } : content };
            fixture.Show();
        }
        else if (id == "command-shortcuts") Call(feature, "OpenCommandShortcuts");
        else if (id == "radial-profiles")
        {
            var settings = (StackPanel)feature.GetType().GetProperty("SettingsView", Members)!.GetValue(feature)!;
            var button = settings.Children.OfType<Button>().Last();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        else Call(feature, "Open");
        await ExportWindow();

        async Task ExportWindow()
        {
            await Task.Delay(700);
            var window = Application.Current.Windows.Cast<Window>().Last(view => view.IsVisible && view.ShowActivated);
            File.WriteAllText(ready, window.Title);
            await Task.Delay(TimeSpan.FromSeconds(50));
            if (window.IsVisible) window.Close();
        }
    }

    private static async Task RecordSummons(object command, string path, int repetitions)
    {
        await Task.Delay(600);
        var rows = new List<string> { "Sample,FocusMs,ShowMs,LoadedMs,ContentRenderedMs,ActivateMs,ConstructMs,ConfigureMs" };
        for (int i = 0; i < repetitions; i++)
        {
            long start = Stopwatch.GetTimestamp();
            Call(command, "Open");
            var overlay = (Window)Field(command, "overlay");
            var search = (TextBox)Field(((Border)overlay.Content).Child, "Search");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            while ((!search.IsKeyboardFocused || search.ActualWidth <= 0) && !timeout.IsCancellationRequested && overlay.IsVisible)
                await Task.Delay(5);
            double focus = search.IsKeyboardFocused && search.ActualWidth > 0 ? Stopwatch.GetElapsedTime(start).TotalMilliseconds : double.NaN;
            (double Show, double Loaded, double Rendered, double Activate) phases;
            do
            {
                phases = (ValueTuple<double, double, double, double>)command.GetType().GetProperty("CommandPresentation", Members)!.GetValue(command)!;
                if (!double.IsNaN(phases.Rendered)) break;
                await Task.Delay(10);
            } while (!timeout.IsCancellationRequested && overlay.IsVisible);
            var (construct, configure, _) = (ValueTuple<double, double, double>)command.GetType()
                .GetProperty("CommandOpenTimings", Members)!.GetValue(command)!;
            if (repetitions == 1 || i > 0)
                rows.Add(FormattableString.Invariant($"{i + 1},{focus:F4},{phases.Show:F4},{phases.Loaded:F4},{phases.Rendered:F4},{phases.Activate:F4},{construct:F4},{configure:F4}"));
            if (overlay.IsVisible) overlay.Close();
            await Task.Delay(70);
        }
        File.WriteAllLines(path, rows);
    }

    private static async Task Run(object tray, string scenario, string ready, string profile)
    {
        var registry = Field(tray, "features");
        if (scenario == "capture-keyboard")
        {
            await RecordCaptureKeyboard(ready);
            return;
        }
        if (scenario == "peak-meter-updates")
        {
            await RecordPeakMeterUpdates(ready);
            return;
        }
        object Feature(string name) => Call(registry, "Active", name)
            ?? throw new InvalidOperationException($"Feature {name} did not start.");
        if (scenario == "mixer" || scenario.StartsWith("mixer-samples", StringComparison.Ordinal))
        {
            const string modePrefix = "mixer-samples-";
            var preview = Type("Theme.Environment").GetMethod("PreviewMotion", Members)!;
            var mode = scenario.StartsWith(modePrefix, StringComparison.Ordinal)
                ? Enum.Parse(Type("Motion.MotionLevel"), scenario[modePrefix.Length..], ignoreCase: true) : null;
            if (mode is not null) preview.Invoke(null, [mode]);
            try { await RecordMixer(tray, Feature("volume-mixer"), ready, profile, scenario != "mixer"); }
            finally { if (mode is not null) preview.Invoke(null, [null]); }
            return;
        }
        if (scenario == "tiling")
        {
            await RecordTiling(ready, profile);
            return;
        }
        if (scenario == "rich-list")
        {
            await RecordList(ready);
            return;
        }
        if (scenario == "camera")
        {
            await RecordCamera(tray, ready);
            return;
        }
        if (scenario == "camera-formats")
        {
            await RecordCameraFormats(ready);
            return;
        }
        if (scenario == "camera-reader")
        {
            await RecordCameraReader(ready);
            return;
        }
        if (scenario == "recording-exclusion")
        {
            await RecordExclusion(ready);
            return;
        }
        if (scenario == "recording-overlays")
        {
            await RecordOverlays(Feature("screen-capture"), Feature("dynamic-island"), ready);
            return;
        }
        if (scenario is "recording-stop" or "recording-overhead")
        {
            await RecordStopRoutes(tray, Feature("screen-capture"), ready, scenario == "recording-overhead");
            return;
        }
        if (scenario.StartsWith("utility-", StringComparison.Ordinal))
        {
            await RunUtility(tray, registry, scenario["utility-".Length..], ready);
            return;
        }
        if (scenario is "command-cold" or "command-warm")
        {
            await RecordSummons(Feature("command-bar"), ready, scenario == "command-warm" ? 21 : 1);
            return;
        }
        if (scenario == "command-first-input")
        {
            var command = Feature("command-bar");
            Call(command, "Open");
            var popup = (Window)Field(command, "overlay");
            try
            {
                var view = ((Border)popup.Content).Child;
                var search = (TextBox)Field(view, "Search");
                var results = (ListBox)Field(view, "Results");
                var category = view.GetType().GetProperty("Category", Members)!;
                Press(Key.Right);
                if (category.GetValue(view)?.ToString() != "Tools")
                    throw new InvalidOperationException("The first arrow key did not initialize and select the next category.");
                Press(Key.Escape);
                if (category.GetValue(view)?.ToString() != "All")
                    throw new InvalidOperationException("Escape did not restore all categories.");
                search.Text = "2+2";
                if (results.SelectedItem is not { } selection ||
                    selection.GetType().GetProperty("Label")?.GetValue(selection) is not "4")
                    throw new InvalidOperationException("The first query did not immediately select the calculation result.");
                File.WriteAllText(ready, "Right selected Tools, Escape restored All, and the first query immediately selected 4.");

                void Press(Key key) => search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(popup), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            }
            finally { if (popup.IsVisible) popup.Close(); }
            return;
        }
        var island = Feature("dynamic-island");
        await Task.Delay(750);
        var islandWindow = (Window)Field(island, "window");
        if (!islandWindow.IsVisible) throw new InvalidOperationException("The Island must be visible.");
        using var player = scenario == "music" ? await StartAudio(profile) : null;
        if (player is not null)
        {
            for (int tries = 0; tries < 30 && (OptionalField(island, "compactMusic") as FrameworkElement)?.IsVisible != true; tries++)
                await Task.Delay(200);
            var compact = OptionalField(island, "compactMusic") as FrameworkElement;
            if (compact?.IsVisible != true) throw new InvalidOperationException("Dako did not show the playing media fixture.");
        }
        File.WriteAllText(ready, Environment.ProcessId.ToString());
        await Task.Delay(TimeSpan.FromSeconds(3));
        var body = (FrameworkElement)Field(island, "capsule");
        var sizingPlate = OptionalField(body, "layout") as FrameworkElement ?? body;
        int sizeChanges = 0;
        double? highlightDelay = null;
        double? commandReady = null;
        (double Construct, double Configure, double Present)? commandPhases = null;
        SizeChangedEventHandler sizeChanged = (_, _) => sizeChanges++;
        sizingPlate.SizeChanged += sizeChanged;
        var samples = new List<(long Tick, double Timeline, int Layouts)>(4400);
        var workingSet = new List<(int Leg, long PrivateBytes, long ManagedBytes)>();
        using var process = Process.GetCurrentProcess();
        long start = Stopwatch.GetTimestamp();
        int layouts = 0;
        var root = (FrameworkElement)islandWindow.Content;
        EventHandler layout = (_, _) => layouts++;
        EventHandler rendering = (_, e) =>
        {
            double timeline = ((RenderingEventArgs)e).RenderingTime.TotalMilliseconds;
            if (samples.Count == 0 || samples[^1].Timeline != timeline)
            {
                samples.Add((Stopwatch.GetTimestamp(), timeline, layouts));
                layouts = 0;
            }
        };
        root.LayoutUpdated += layout;
        CompositionTarget.Rendering += rendering;
        switch (scenario)
        {
            case "island":
                island.GetType().GetProperty("pinned", Members)!.SetValue(island, true);
                for (int i = 0; i < 20; i++)
                {
                    Call(island, "SetExpanded", true);
                    await Task.Delay(600);
                    Call(island, "SetExpanded", false);
                    await Task.Delay(600);
                }
                break;
            case "music":
                await Task.Delay(TimeSpan.FromSeconds(60));
                break;
            case "split":
                for (int i = 0; i < 100; i++)
                {
                    Call(body, "SetActivities", i % 2 == 0, false);
                    await Task.Delay(600);
                    if ((i + 1) % 10 == 0)
                    {
                        GC.Collect();
                        process.Refresh();
                        workingSet.Add((i + 1, process.PrivateMemorySize64, GC.GetTotalMemory(false)));
                    }
                }
                break;
            case "switcher":
                var switcher = Feature("app-switcher");
                Call(switcher, "ShowPicker", IntPtr.Zero, 0);
                await Task.Delay(2000);
                break;
            case "command":
                var command = Feature("command-bar");
                long requested = Stopwatch.GetTimestamp();
                Call(command, "Open");
                if (command.GetType().GetProperty("CommandOpenTimings", Members)?.GetValue(command) is ValueTuple<double, double, double> phases)
                    commandPhases = phases;
                var overlay = (Window)Field(command, "overlay");
                var search = (TextBox)Field(((Border)overlay.Content).Child, "Search");
                for (int i = 0; i < 8 && (!search.IsKeyboardFocused || search.ActualWidth <= 0); i++)
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
                if (search.IsKeyboardFocused && search.ActualWidth > 0)
                    commandReady = Stopwatch.GetElapsedTime(requested).TotalMilliseconds;
                foreach (char c in "1234*2")
                {
                    search.AppendText(c.ToString());
                    await Task.Delay(90);
                }
                await Task.Delay(600);
                overlay.Close();
                await Task.Delay(400);
                break;
            case "radial":
                var radial = Feature("radial-menu");
                Call(radial, "Open");
                if (OptionalField(radial, "overlay") is not Window radialWindow)
                    throw new InvalidOperationException("The radial window did not open.");
                await Task.Delay(400);
                var slots = Visuals((DependencyObject)radialWindow.Content).OfType<Button>().Where(b => b.Width == 56).Take(2).ToArray();
                var wedge = Visuals((DependencyObject)radialWindow.Content).OfType<RadialPath>().First();
                Enter(slots[0]);
                await Task.Delay(420);
                var selectedVisual = wedge.RenderTransform is RotateTransform ? (DependencyObject)wedge.RenderTransform : wedge;
                var changed = DependencyPropertyDescriptor.FromProperty(
                    selectedVisual is RotateTransform ? RotateTransform.AngleProperty : UIElement.OpacityProperty, selectedVisual.GetType());
                long request = 0;
                EventHandler sample = (_, _) => highlightDelay ??= Stopwatch.GetElapsedTime(request).TotalMilliseconds;
                changed.AddValueChanged(selectedVisual, sample);
                try
                {
                    request = Stopwatch.GetTimestamp();
                    Enter(slots[1]);
                    await Task.Delay(1000);
                }
                finally { changed.RemoveValueChanged(selectedVisual, sample); }
                break;
            case "sheen":
            case "sheen-control":
                var picker = Feature("command-bar");
                Call(picker, "Open");
                var surface = ((Window)Field(picker, "overlay")).Content;
                surface.GetType().GetProperty("PointerSheen", Members)!.SetValue(surface, scenario == "sheen");
                Call(surface, "SetSheenActive", true);
                for (int i = 0; i < 160; i++)
                {
                    Call(surface, "MoveSheen", new Point(100 + 70 * Math.Sin(i * .11), 32 + 18 * Math.Cos(i * .13)));
                    await Task.Delay(16);
                }
                break;
            default: throw new ArgumentException($"Unknown scenario {scenario}.");
        }
        CompositionTarget.Rendering -= rendering;
        root.LayoutUpdated -= layout;
        sizingPlate.SizeChanged -= sizeChanged;
        File.WriteAllText(ready + ".size", sizeChanges.ToString());
        if (commandPhases is { } phasesResult)
            File.WriteAllText(ready + ".phases", FormattableString.Invariant($"{phasesResult.Construct:F4},{phasesResult.Configure:F4},{phasesResult.Present:F4}"));
        if (commandReady is { } readyMs) File.WriteAllText(ready + ".usable", FormattableString.Invariant($"{readyMs:F4}"));
        if (highlightDelay is { } latency) File.WriteAllText(ready + ".latency", FormattableString.Invariant($"{latency:F4}"));
        if (workingSet.Count > 0)
            File.WriteAllLines(ready + ".memory.csv", new[] { "Leg,PrivateBytes,ManagedBytes" }.Concat(workingSet.Select(sample =>
                FormattableString.Invariant($"{sample.Leg},{sample.PrivateBytes},{sample.ManagedBytes}"))));
        using (var rows = new StreamWriter(ready + ".wpf.csv"))
        {
            rows.WriteLine("ElapsedMs,CallbackDeltaMs,TimelineDeltaMs,LayoutNotifications");
            var last = (Tick: start, Timeline: 0d, Layouts: 0);
            foreach (var sample in samples)
            {
                double elapsed = Stopwatch.GetElapsedTime(start, sample.Tick).TotalMilliseconds;
                double gap = Stopwatch.GetElapsedTime(last.Tick, sample.Tick).TotalMilliseconds;
                double timeline = last.Timeline == 0 ? 0 : sample.Timeline - last.Timeline;
                rows.WriteLine(FormattableString.Invariant($"{elapsed:F4},{gap:F4},{timeline:F4},{sample.Layouts}"));
                last = sample;
            }
        }
        File.WriteAllText(ready + ".done", scenario);
        // Keep the same process alive through the tail of the ETW capture.
        await Task.Delay(TimeSpan.FromSeconds(8));
    }

    private static void Enter(UIElement slot) =>
        slot.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visuals(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void FixtureWindows(string ready)
    {
        var app = new Application();
        for (int i = 0; i < 30; i++)
        {
            var window = new Window { Title = $"Motion benchmark window {i + 1}", Width = 250, Height = 125,
                Left = 30 + (i % 6) * 115, Top = 160 + (i / 6) * 70, ShowActivated = false,
                Content = new TextBlock { Text = $"Test window {i + 1}", Margin = new Thickness(12) } };
            window.Show();
        }
        File.WriteAllText(ready, Environment.ProcessId.ToString());
        app.Run();
    }

    private static async Task RecordPeakMeterUpdates(string output)
    {
        var kind = Type("Controls.PeakMeter");
        var meter = (FrameworkElement)Activator.CreateInstance(kind, nonPublic: true)!;
        meter.Width = 80;
        var set = (Action<double>)kind.GetMethod("Set", Members)!.CreateDelegate(typeof(Action<double>), meter);
        var preview = Type("Theme.Environment").GetMethod("PreviewMotion", Members)!;
        preview.Invoke(null, [Enum.Parse(Type("Motion.MotionLevel"), "Off")]);
        var host = new Window { Content = meter, Width = 160, Height = 80, ShowInTaskbar = false };
        try
        {
            host.Show();
            await Task.Delay(200);
            set(.5);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            long bytes = 0;
            const int updates = 240;
            for (int i = 0; i < updates; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                set(Value(i));
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            File.WriteAllLines(output, ["Motion,Updates,ManagedBytes", $"Off,{updates},{bytes}"]);
        }
        finally { host.Close(); preview.Invoke(null, [null]); }

        static double Value(int step) => (step * 73 % 127 + 1) / 128d;
    }

    private static async Task RecordMixer(object tray, object sound, string output, string profile, bool measureSamples)
    {
        using var player = await StartAudio(profile);
        var audio = sound.GetType().GetProperty("PanelAudio", Members)!.GetValue(sound)
            ?? throw new InvalidOperationException("Windows playback audio is unavailable.");
        var createMixer = Type("MenuPanel.TrayPanelSections").GetMethod("Mixer", Members)!;
        int samples = 0, allocatedSamples = 0;
        long sampleBytes = 0, maxSampleBytes = 0, audioBytes = 0, meterBytes = 0;
        object?[] arguments = [audio, Field(tray, "input"), (Action)(() => { })];
        var parameters = createMixer.GetParameters();
        if (measureSamples && (parameters.Length != 4 || parameters[3].ParameterType != typeof(Action<long, long>)))
            throw new InvalidOperationException("The Dako build does not expose separate mixer allocation counters.");
        Action<long, long>? countSample = measureSamples ? CountSample : null;
        var mixer = createMixer.Invoke(null, parameters.Length == 4 ? [.. arguments, countSample] : arguments);
        var host = new Window { Width = 420, Height = 540, Title = "Dako mixer benchmark", Content = mixer, ShowInTaskbar = false };
        using var process = Process.GetCurrentProcess();
        using var file = new StreamWriter(output) { AutoFlush = true };
        file.WriteLine(measureSamples
            ? "State,WallSeconds,ProcessCpuSeconds,ProcessManagedBytes,Samples,AllocatingSamples,SampleBytes,MaxSampleBytes,AudioReadBytes,MeterUpdateBytes"
            : "State,WallSeconds,ProcessCpuSeconds,ProcessManagedBytes");
        try
        {
            host.Show();
            await Sample("visible");
            host.Hide();
            await Sample("hidden");
        }
        finally { host.Close(); }

        async Task Sample(string state)
        {
            await Task.Delay(3000);
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            long bytes = GC.GetTotalAllocatedBytes(precise: true);
            samples = allocatedSamples = 0;
            sampleBytes = maxSampleBytes = audioBytes = meterBytes = 0;
            long tick = Stopwatch.GetTimestamp();
            await Task.Delay(TimeSpan.FromSeconds(measureSamples ? 8 : 60));
            var wall = Stopwatch.GetElapsedTime(tick).TotalSeconds;
            process.Refresh();
            string row = FormattableString.Invariant($"{state},{wall:F3},{(process.TotalProcessorTime - cpu).TotalSeconds:F3},{GC.GetTotalAllocatedBytes(precise: true) - bytes}");
            if (measureSamples) row += FormattableString.Invariant($",{samples},{allocatedSamples},{sampleBytes},{maxSampleBytes},{audioBytes},{meterBytes}");
            file.WriteLine(row);
            if (measureSamples && (state == "visible" ? samples == 0 : samples != 0))
                throw new InvalidOperationException($"The mixer sampled an unexpected number of times while {state}.");
        }

        void CountSample(long audio, long meter)
        {
            long bytes = audio + meter;
            samples++;
            if (bytes > 0) allocatedSamples++;
            sampleBytes += bytes;
            audioBytes += audio;
            meterBytes += meter;
            maxSampleBytes = Math.Max(maxSampleBytes, bytes);
        }
    }

    private static async Task RecordExclusion(string output)
    {
        const int width = 192, height = 128;
        var region = new System.Drawing.Rectangle(96, 160, width, height);
        var backdrop = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.Lime };
        Place(backdrop, region);
        backdrop.Show();
        Place(backdrop, region);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            var tryHardware = (Task)Type("RecordingBackend").GetMethod("TryHardwareAsync", Members)!
                .Invoke(null, [region, timeout.Token])!;
            await tryHardware;
            var hardware = (string[]?)tryHardware.GetType().GetProperty("Result")!.GetValue(tryHardware);
            var ffmpeg = (string?)Type("Ffmpeg").GetProperty("ExecutablePath", Members)!.GetValue(null)
                ?? throw new InvalidOperationException("FFmpeg is unavailable.");
            using var file = new StreamWriter(output) { AutoFlush = true };
            file.WriteLine("Backend,Overlay,Frames,SceneFrames,OverlayFrames");
            await CapturePair("gdigrab", null);
            if (hardware is not null) await CapturePair("ddagrab", hardware);

            async Task CapturePair(string backend, string[]? options)
            {
                await Capture(backend, options, excluded: true);
                await Capture(backend, options, excluded: false);
            }

            async Task Capture(string backend, string[]? options, bool excluded)
            {
                var overlay = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.Magenta };
                if (excluded) Type("OverlayHost").GetMethod("ExcludeFromCapture", Members)!.Invoke(null, [overlay]);
                var overlayBounds = new System.Drawing.Rectangle(region.X + 56, region.Y + 32, 80, 64);
                Place(overlay, overlayBounds);
                overlay.Show();
                Place(overlay, overlayBounds);
                try
                {
                    await Task.Delay(350, timeout.Token);
                    using var take = (IDisposable)Activator.CreateInstance(Type("DesktopRecording"), Members,
                        null, [region, false, false, null, options], null)!;
                    if (excluded && options is null) await CheckLiveTimer(take);
                    else await Task.Delay(1150, timeout.Token);
                    await (Task)Call(take, "FinishAsync")!;
                    int sceneFrames = 0, overlayFrames = 0;
                    int frames = await InspectRecording(ffmpeg, take, width, height, pixels =>
                    {
                        int scene = (16 * width + 16) * 3;
                        int center = (64 * width + 96) * 3;
                        if (pixels[scene] < 45 && pixels[scene + 1] > 210 && pixels[scene + 2] < 45) sceneFrames++;
                        if (pixels[center] > 210 && pixels[center + 1] < 45 && pixels[center + 2] > 210) overlayFrames++;
                    }, timeout.Token);
                    file.WriteLine($"{backend},{(excluded ? "excluded" : "included")},{frames},{sceneFrames},{overlayFrames}");
                    if (frames < 5 || sceneFrames != frames) throw new InvalidOperationException("The synthetic scene was not visible in every captured frame.");
                    if (overlayFrames != (excluded ? 0 : frames)) throw new InvalidOperationException("Recorded overlay visibility did not match the requested capture affinity.");
                }
                finally { overlay.Close(); }
            }

            async Task CheckLiveTimer(object recording)
            {
                var presence = (FrameworkElement)Activator.CreateInstance(Type("RecordingPresence"), Members,
                    null, [(Action)(() => { })], null)!;
                var elapsed = recording.GetType().GetProperty("Elapsed", Members)!;
                Func<TimeSpan> read = () => (TimeSpan)elapsed.GetValue(recording)!;
                presence.GetType().GetMethod("Attach", Members)!.Invoke(presence, [read, null]);
                var owner = new Window { Content = presence, Width = 260, Height = 70, Left = 650, Top = 360,
                    WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
                owner.Show();
                var previewMotion = Type("Theme.Environment").GetMethod("PreviewMotion", Members)!;
                try
                {
                    var label = (DependencyObject)Field(presence, "elapsed");
                    using var timings = new StreamWriter(output + ".timer.csv") { AutoFlush = true };
                    timings.WriteLine("Backend,Motion,WallSeconds,Before,After,Accepted");
                    foreach (var level in Enum.GetValues(Type("Motion.MotionLevel")))
                    {
                        previewMotion.Invoke(null, [level]);
                        var dialog = (Task<bool>)Type("DakoDialogs").GetMethod("Confirm", Members)!
                            .Invoke(null, [owner, "Recording verification", "Recording fixture"])!;
                        var sheet = owner.OwnedWindows.Cast<Window>().Single();
                        string before = System.Windows.Automation.AutomationProperties.GetName(label);
                        long start = Stopwatch.GetTimestamp();
                        await Task.Delay(TimeSpan.FromSeconds(5.25), timeout.Token);
                        string after = System.Windows.Automation.AutomationProperties.GetName(label);
                        double wall = Stopwatch.GetElapsedTime(start).TotalSeconds;
                        sheet.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(sheet),
                            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                        bool accepted = await dialog.WaitAsync(timeout.Token);
                        timings.WriteLine(FormattableString.Invariant($"gdigrab,{level},{wall:F3},{before},{after},{accepted}"));
                        if (accepted || Math.Abs(Seconds(after) - Seconds(before) - wall) > 1.5)
                            throw new InvalidOperationException($"The recording timer did not track elapsed time with {level} motion.");
                    }
                }
                finally { previewMotion.Invoke(null, [null]); owner.Close(); }

                static int Seconds(string value)
                {
                    var fields = value.Split(':');
                    return int.Parse(fields[0]) * 60 + int.Parse(fields[1]);
                }
            }
        }
        finally { backdrop.Close(); }

    }

    private static void Place(Window window, System.Drawing.Rectangle bounds) =>
        Type("WindowStateHelper").GetMethod("PlacePhysical", Members)!.Invoke(null, [window, bounds]);

    private static async Task RecordCaptureKeyboard(string output)
    {
        const int width = 192, height = 128, channels = 4;
        var bounds = new System.Drawing.Rectangle(96, 160, width, height);
        var source = Enumerable.Range(0, width * height * channels).Select(index => (byte)(index * 17 + index / 19)).ToArray();
        var bitmap = BitmapSource.Create(width, height, 144, 144, PixelFormats.Bgra32, null, source, width * channels);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var show = Type("CaptureSelection").GetMethod("Show", Members)!;
        var capture = Start();
        await Press(Key.Right, Key.Down, Key.Enter);
        await capture.WaitAsync(timeout.Token);
        var selection = capture.GetType().GetProperty("Result")!.GetValue(capture)
            ?? throw new InvalidOperationException("Enter did not capture a selection.");
        var captured = (System.Drawing.Rectangle)selection.GetType().GetProperty("Pixels")!.GetValue(selection)!;
        var want = new System.Drawing.Rectangle(bounds.X + 73, bounds.Y + 49, 48, 32);
        if (captured != want) throw new InvalidOperationException($"Keyboard selection captured {captured} instead of {want}.");
        var cropped = (BitmapSource)selection.GetType().GetProperty("Image")!.GetValue(selection)!;
        var actual = new byte[want.Width * want.Height * channels];
        cropped.CopyPixels(actual, want.Width * channels, 0);
        for (int y = 0; y < want.Height; y++)
            if (!actual.AsSpan(y * want.Width * channels, want.Width * channels)
                .SequenceEqual(source.AsSpan(((49 + y) * width + 73) * channels, want.Width * channels)))
                throw new InvalidOperationException("The captured crop differed from the frozen source pixels.");

        var canceled = Start();
        await Press(Key.Escape);
        await canceled.WaitAsync(timeout.Token);
        if (canceled.GetType().GetProperty("Result")!.GetValue(canceled) is not null)
            throw new InvalidOperationException("Escape returned a capture.");
        var point = Start(pointOnly: true);
        await Press(Key.Right, Key.Down, Key.Enter);
        await point.WaitAsync(timeout.Token);
        var picked = point.GetType().GetProperty("Result")!.GetValue(point)
            ?? throw new InvalidOperationException("Enter did not pick a pixel.");
        var pickedBounds = (System.Drawing.Rectangle)picked.GetType().GetProperty("Pixels")!.GetValue(picked)!;
        if (pickedBounds != new System.Drawing.Rectangle(bounds.X + width / 2, bounds.Y + height / 2, 1, 1))
            throw new InvalidOperationException($"Unexpected point selection: {pickedBounds}");
        var pickedPixel = (BitmapSource)picked.GetType().GetProperty("Image")!.GetValue(picked)!;
        var pickedBytes = new byte[channels];
        pickedPixel.CopyPixels(pickedBytes, channels, 0);
        if (!pickedBytes.AsSpan().SequenceEqual(source.AsSpan((height / 2 * width + width / 2) * channels, channels)))
            throw new InvalidOperationException("The point selection differs from the frozen pixel.");
        File.WriteAllLines(output, ["Enter,Escape,CaptureExcluded,X,Y,Width,Height,BytesMatch,PointBytesMatch",
            $"True,True,True,{captured.X},{captured.Y},{captured.Width},{captured.Height},True,True"]);

        Task Start(bool pointOnly = false) => (Task)show.Invoke(null, [bitmap, bounds, pointOnly, true, timeout.Token])!;

        async Task Press(params Key[] keys)
        {
            var window = Application.Current.Windows.Cast<Window>().Last(view => view.IsVisible && view.ShowActivated);
            CheckAffinity(window, 0x11);
            var root = (Grid)window.Content;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
            root.Focus();
            if (!root.IsKeyboardFocused) throw new InvalidOperationException("The selection overlay did not receive keyboard focus.");
            foreach (var key in keys)
                root.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(root), Environment.TickCount, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
    }

    private static async Task RecordStopRoutes(object tray, object capture, string output, bool measureOverhead)
    {
        var region = new System.Drawing.Rectangle(96, 160, 192, 128);
        var backdrop = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.Lime };
        Place(backdrop, region);
        backdrop.Show();
        Place(backdrop, region);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(measureOverhead ? 75 : 45));
        using var file = new StreamWriter(output) { AutoFlush = true };
        using var overhead = measureOverhead ? new StreamWriter(output + ".cpu.csv") { AutoFlush = true } : null;
        file.WriteLine("Route,RecordingWindowExcluded,ShortcutRegistered,ElapsedMs,ReviewExposed,ReviewFocused,ElapsedStops");
        overhead?.WriteLine("Scenario,Backend,WallSeconds,AppCpuSeconds,BackendCpuSeconds");
        try
        {
            if (overhead is not null)
            {
                using var bare = (IDisposable)Activator.CreateInstance(Type("DesktopRecording"), Members,
                    null, [region, false, false, null, null], null)!;
                await MeasureCpu("bare", bare);
                await ((Task)Call(bare, "FinishAsync")!).WaitAsync(timeout.Token);
            }
            await Sample("enter", false);
            if (!measureOverhead) await Sample("global-shortcut", true);
        }
        finally { backdrop.Close(); }

        async Task Sample(string route, bool shortcut)
        {
            await ((Task)Call(capture, "StartRecording", region, false, false, false, timeout.Token, false)!).WaitAsync(timeout.Token);
            var recorder = (Window)Field(capture, "recorder");
            CheckAffinity(recorder, 0x11);
            var take = Field(capture, "recording");
            var elapsedProperty = take.GetType().GetProperty("Elapsed", Members)!;
            TimeSpan ReadElapsed() => (TimeSpan)elapsedProperty.GetValue(take)!;
            await Task.Delay(500, timeout.Token);
            if (overhead is not null) await MeasureCpu("with-ui", take);
            var recorderButtons = Visuals(recorder).OfType<Button>().Where(button => button.IsVisible).ToArray();
            var stop = recorderButtons.Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == Text("IslandStopRecording"));
            bool registered = false;
            if (shortcut)
            {
                var hotkeys = Field(tray, "hotkeys");
                var binding = ((System.Collections.IDictionary)Field(hotkeys, "bindings")).Values.Cast<object>()
                    .Single(item => (string)item.GetType().GetProperty("Id", Members)!.GetValue(item)! == "capture.open");
                var bindingType = binding.GetType();
                registered = (bool)bindingType.GetProperty("Registered", Members)!.GetValue(binding)!;
                if (!registered) throw new InvalidOperationException("The fixture's capture shortcut could not be registered.");
                int nativeId = (int)bindingType.GetProperty("NativeId", Members)!.GetValue(binding)!;
                var current = bindingType.GetProperty("Current", Members)!.GetValue(binding)!;
                var key = (uint)current.GetType().GetProperty("Key")!.GetValue(current)!;
                var modifiers = (uint)current.GetType().GetProperty("Modifiers")!.GetValue(current)!;
                var source = (HwndSource)Field(hotkeys, "source");
                SendMessage(source.Handle, 0x0312, new IntPtr(nativeId), new IntPtr((key << 16) | modifiers));
            }
            else
            {
                stop.Focus();
                if (!stop.IsKeyboardFocused) throw new InvalidOperationException("The recording stop button did not receive keyboard focus.");
                stop.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(stop), Environment.TickCount,
                    Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            }
            using var transition = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            transition.CancelAfter(TimeSpan.FromSeconds(9));
            while (capture.GetType().GetProperty("LiveRecording", Members)!.GetValue(capture) is not null)
                await Task.Delay(20, transition.Token);
            var end = ReadElapsed();
            await Task.Delay(200, timeout.Token);
            var exportButton = Visuals(recorder).OfType<Button>().SingleOrDefault(button => button.IsVisible &&
                Equals(button.Content, Text("RecordingExportAction")));
            bool review = exportButton is not null;
            bool reviewFocused = exportButton?.IsKeyboardFocused == true;
            bool stopped = ReadElapsed() == end;
            file.WriteLine(FormattableString.Invariant($"{route},True,{registered},{end.TotalMilliseconds:F1},{review},{reviewFocused},{stopped}"));
            if (!review || (!shortcut && !reviewFocused) || !stopped || recorder.Height <= 105)
                throw new InvalidOperationException("The stopped capture did not open its review controls with the expected keyboard focus.");
            recorder.Close();
            var sheet = recorder.OwnedWindows.Cast<Window>().Single();
            var discard = Visuals(sheet).OfType<Button>().Single(button => Equals(button.Content, Text("DialogContinue")));
            discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (recorder.IsVisible) await Task.Delay(20, timeout.Token);
        }

        async Task MeasureCpu(string name, object take)
        {
            using var app = Process.GetCurrentProcess();
            var backend = (Process)Field(take, "video");
            string backendName = backend.StartInfo.ArgumentList.Contains("gdigrab") ? "gdigrab" : "hardware";
            await Task.Delay(1000, timeout.Token);
            app.Refresh();
            backend.Refresh();
            var appBefore = app.TotalProcessorTime;
            var backendBefore = backend.TotalProcessorTime;
            long start = Stopwatch.GetTimestamp();
            await Task.Delay(TimeSpan.FromSeconds(15), timeout.Token);
            double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            app.Refresh();
            backend.Refresh();
            overhead!.WriteLine(FormattableString.Invariant($"{name},{backendName},{seconds:F3},{(app.TotalProcessorTime - appBefore).TotalSeconds:F3},{(backend.TotalProcessorTime - backendBefore).TotalSeconds:F3}"));
        }

        static string Text(string key) => (string)Type("ShellStrings").GetMethod("Text", Members)!.Invoke(null, [key])!;
    }

    private static async Task RecordOverlays(object capture, object island, string output)
    {
        const int width = 768, height = 272;
        var region = new System.Drawing.Rectangle(96, 160, width, height);
        var backdrop = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.Lime };
        var ffmpeg = (string?)Type("Ffmpeg").GetProperty("ExecutablePath", Members)!.GetValue(null)
            ?? throw new InvalidOperationException("FFmpeg is unavailable.");
        var previewMotion = Type("Theme.Environment").GetMethod("PreviewMotion", Members)!;
        previewMotion.Invoke(null, [Enum.Parse(Type("Motion.MotionLevel"), "Full")]);
        Place(backdrop, region);
        backdrop.Show();
        Place(backdrop, region);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        try
        {
            var tryHardware = (Task)Type("RecordingBackend").GetMethod("TryHardwareAsync", Members)!
                .Invoke(null, [region, timeout.Token])!;
            await tryHardware;
            var hardware = (string[]?)tryHardware.GetType().GetProperty("Result")!.GetValue(tryHardware);
            using var file = new StreamWriter(output) { AutoFlush = true };
            file.WriteLine("Backend,ClickFeedback,Frames,SceneFrames,ToolbarFrames,IslandFrames,ThumbnailFrames,RippleFrames");
            await Sample("gdigrab", null, include: false);
            await Sample("gdigrab", null, include: true);
            if (hardware is not null)
            {
                await Sample("ddagrab", hardware, include: false);
                await Sample("ddagrab", hardware, include: true);
            }

            async Task Sample(string backend, string[]? options, bool include)
            {
                Call(capture, "Open");
                var toolbar = (Window)Field(capture, "menu");
                var islandWindow = (Window)Field(island, "window");
                var thumbnails = Activator.CreateInstance(Type("CaptureThumbnails"), nonPublic: true)!;
                using var ripple = (IDisposable)Activator.CreateInstance(Type("RecordingClickFeedback"), Members,
                    null, [null, backdrop.Dispatcher, include], null)!;
                try
                {
                    var screenType = System.Type.GetType("System.Windows.Forms.Screen, System.Windows.Forms", throwOnError: true)!;
                    var screen = screenType.GetMethod("FromHandle")!.Invoke(null, [new WindowInteropHelper(backdrop).Handle]);
                    var picture = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr32, null, new byte[256], 32);
                    Type("CaptureThumbnails").GetMethod("Show", Members)!.Invoke(thumbnails, [picture, null, screen, null, (Action)(() => { }), null]);
                    var thumbnail = ((System.Collections.IEnumerable)Field(thumbnails, "cards")).Cast<System.Runtime.CompilerServices.ITuple>()
                        .Select(entry => (Window)entry[0]!).Single();
                    await Task.Delay(350, timeout.Token);
                    var toolbarBounds = Seat(toolbar, 24, 24, 420, 60);
                    var islandBounds = Seat(islandWindow, 24, 140, 260, 44);
                    var thumbBounds = Seat(thumbnail, 544, 24, 164, 110);
                    var ripplePoint = new System.Drawing.Point(region.X + 452, region.Y + 180);
                    var rippleBounds = new System.Drawing.Rectangle(428, 156, 48, 48);
                    using var take = (IDisposable)Activator.CreateInstance(Type("DesktopRecording"), Members,
                        null, [region, false, false, null, options], null)!;
                    for (int step = 0; step < 12; step++)
                    {
                        CheckPosition(toolbar, toolbarBounds);
                        CheckPosition(islandWindow, islandBounds);
                        CheckPosition(thumbnail, thumbBounds);
                        Call(ripple, "Show", ripplePoint, include);
                        if (((System.Collections.IEnumerable)Field(ripple, "active")).Cast<Window>().LastOrDefault() is not { } ring)
                            throw new InvalidOperationException("The live click ripple fixture did not display.");
                        CheckAffinity(ring, include ? 0u : 0x11u);
                        await Task.Delay(120, timeout.Token);
                    }
                    await (Task)Call(take, "FinishAsync")!;
                    int scene = 0, bars = 0, islands = 0, thumbs = 0, ripples = 0;
                    int frames = await InspectRecording(ffmpeg, take, width, height, pixels =>
                    {
                        if (Green(pixels, 8, 8)) scene++;
                        if (ContainsOverlay(pixels, toolbarBounds)) bars++;
                        if (ContainsOverlay(pixels, islandBounds)) islands++;
                        if (ContainsOverlay(pixels, thumbBounds)) thumbs++;
                        if (ContainsOverlay(pixels, rippleBounds)) ripples++;
                    }, timeout.Token);
                    file.WriteLine($"{backend},{(include ? "included" : "excluded")},{frames},{scene},{bars},{islands},{thumbs},{ripples}");
                    if (frames < 10 || scene != frames || bars + islands + thumbs != 0 || (include ? ripples == 0 : ripples != 0))
                        throw new InvalidOperationException("Captured frames did not match the actual overlay exclusion settings.");
                }
                finally { Call(thumbnails, "Clear"); toolbar.Close(); }
            }

            System.Drawing.Rectangle Seat(Window window, int x, int y, int w, int h)
            {
                CheckAffinity(window, 0x11);
                Place(window, new System.Drawing.Rectangle(region.X + x, region.Y + y, w, h));
                return new System.Drawing.Rectangle(x + 8, y + 8, w - 16, h - 16);
            }

            void CheckPosition(Window window, System.Drawing.Rectangle local)
            {
                var center = new System.Drawing.Point(region.X + local.X + local.Width / 2, region.Y + local.Y + local.Height / 2);
                var handle = new WindowInteropHelper(window).Handle;
                var bounds = (System.Drawing.Rectangle)Type("WindowService").GetMethod("Bounds", Members)!.Invoke(null, [handle])!;
                if (!window.IsVisible || !bounds.Contains(center))
                    throw new InvalidOperationException($"Window {window.Title} moved away from its capture sample.");
            }

            static bool Green(byte[] pixels, int x, int y)
            {
                int pixel = (y * width + x) * 3;
                return pixels[pixel] < 60 && pixels[pixel + 1] > 195 && pixels[pixel + 2] < 60;
            }

            static bool ContainsOverlay(byte[] pixels, System.Drawing.Rectangle bounds)
            {
                int different = 0;
                for (int y = bounds.Top; y < bounds.Bottom; y += 2)
                    for (int x = bounds.Left; x < bounds.Right; x += 2)
                        if (!Green(pixels, x, y) && ++different >= 6) return true;
                return false;
            }
        }
        finally { previewMotion.Invoke(null, [null]); backdrop.Close(); }
    }

    private static void CheckAffinity(Window window, uint expected)
    {
        if (!window.IsVisible || !GetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, out uint affinity) || affinity != expected)
            throw new InvalidOperationException($"Window {window.Title} did not have capture affinity 0x{expected:x}.");
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private static async Task<int> InspectRecording(string ffmpeg, object take, int width, int height,
        Action<byte[]> inspect, CancellationToken cancellation)
    {
        var path = (string)take.GetType().GetProperty("VideoPath", Members)!.GetValue(take)!;
        var decode = new ProcessStartInfo(ffmpeg) { CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-v", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1" })
            decode.ArgumentList.Add(arg);
        using var decoder = Process.Start(decode) ?? throw new InvalidOperationException("Could not decode fixture.");
        var error = decoder.StandardError.ReadToEndAsync(cancellation);
        var pixels = new byte[width * height * 3];
        int frames = 0;
        try
        {
            while (await decoder.StandardOutput.BaseStream.ReadAtLeastAsync(pixels, pixels.Length,
                false, cancellation) == pixels.Length)
            {
                inspect(pixels);
                frames++;
            }
            await decoder.WaitForExitAsync(cancellation);
            if (decoder.ExitCode != 0) throw new InvalidOperationException(await error);
            return frames;
        }
        finally { if (!decoder.HasExited) decoder.Kill(); }
    }

    private static void TileSource(string ready)
    {
        var app = new Application();
        var fixture = new Window { Title = "Tiling benchmark source", Width = 380, Height = 245,
            Left = 65, Top = 180, Content = new TextBlock { Text = "Dako tiling fixture", Margin = new Thickness(12) } };
        fixture.Show();
        File.WriteAllText(ready, new WindowInteropHelper(fixture).Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture));
        app.Run();
    }

    private static async Task RecordList(string output)
    {
        var type = Type("Controls.RichList`2").MakeGenericType(typeof(string), typeof(string));
        var list = (ListBox)Activator.CreateInstance(type, Members, null, [(Func<string, string>)(value => value), null], null)!;
        var items = Enumerable.Range(0, 1000).Select(index => $"Fixture row {index:D4}").ToArray();
        Call(list, "Reconcile", (object)items);
        var window = new Window { Width = 420, Height = 540, Title = "Dako list benchmark", ShowInTaskbar = false, Content = list };
        var rows = new List<(long Tick, int Step, int Realized)>(400);
        EventHandler? onFrame = null;
        try
        {
            window.Show();
            await Task.Delay(250);
            var view = Visuals(list).OfType<ScrollViewer>().First();
            var cells = Visuals(list).OfType<VirtualizingStackPanel>().First();
            int step = 0;
            long first = Stopwatch.GetTimestamp();
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            onFrame = (_, _) =>
            {
                rows.Add((Stopwatch.GetTimestamp(), step, cells.Children.Count));
                if (step == 240) { done.TrySetResult(); return; }
                view.ScrollToVerticalOffset((++step / 240d) * view.ScrollableHeight);
            };
            CompositionTarget.Rendering += onFrame;
            await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
            if (rows.Max(row => row.Realized) >= 100 || cells.Children.Count == 0)
                throw new InvalidOperationException("List fixture failed to keep a bounded set of realized containers.");
            var lines = new List<string>(rows.Count + 1) { "Step,ElapsedMs,RenderIntervalMs,RealizedContainers" };
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                double interval = i == 0 ? 0 : Stopwatch.GetElapsedTime(rows[i - 1].Tick, row.Tick).TotalMilliseconds;
                lines.Add(FormattableString.Invariant($"{row.Step},{Stopwatch.GetElapsedTime(first, row.Tick).TotalMilliseconds:F3},{interval:F3},{row.Realized}"));
            }
            File.WriteAllLines(output, lines);
        }
        finally
        {
            if (onFrame is not null) CompositionTarget.Rendering -= onFrame;
            window.Close();
        }
    }

    private static async Task RecordCameraReader(string output)
    {
        using var capture = new Windows.Media.Capture.MediaCapture();
        await capture.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
        {
            SharingMode = Windows.Media.Capture.MediaCaptureSharingMode.SharedReadOnly,
            StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video,
            MemoryPreference = Windows.Media.Capture.MediaCaptureMemoryPreference.Cpu
        });
        var source = capture.FrameSources.Values
            .Where(candidate => candidate.Info.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color)
            .OrderByDescending(candidate => candidate.Info.MediaStreamType == Windows.Media.Capture.MediaStreamType.VideoPreview)
            .First();
        using var file = new StreamWriter(output) { AutoFlush = true };
        file.WriteLine("Path,Seconds,Arrivals,AcquiredFrames,ArrivalsPerSecond,AcquiredPerSecond");
        await Sample("native", await capture.CreateFrameReaderAsync(source));
        await Sample("scaled-bgra", await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8,
            new Windows.Graphics.Imaging.BitmapSize { Width = 320, Height = 180 }));

        async Task Sample(string path, Windows.Media.Capture.Frames.MediaFrameReader reader)
        {
            using (reader)
            {
                int arrivals = 0, acquired = 0;
                reader.AcquisitionMode = Windows.Media.Capture.Frames.MediaFrameReaderAcquisitionMode.Realtime;
                reader.FrameArrived += (sender, _) =>
                {
                    Interlocked.Increment(ref arrivals);
                    using var frame = sender.TryAcquireLatestFrame();
                    if (frame is not null) Interlocked.Increment(ref acquired);
                };
                var status = await reader.StartAsync();
                if (status != Windows.Media.Capture.Frames.MediaFrameReaderStartStatus.Success)
                    throw new InvalidOperationException($"Camera reader could not start for {path} ({status}).");
                await Task.Delay(1500);
                int firstArrival = Volatile.Read(ref arrivals), firstFrame = Volatile.Read(ref acquired);
                long start = Stopwatch.GetTimestamp();
                await Task.Delay(TimeSpan.FromSeconds(30));
                double wall = Stopwatch.GetElapsedTime(start).TotalSeconds;
                int arrivalCount = Volatile.Read(ref arrivals) - firstArrival;
                int acquiredCount = Volatile.Read(ref acquired) - firstFrame;
                await reader.StopAsync();
                file.WriteLine(FormattableString.Invariant($"{path},{wall:F3},{arrivalCount},{acquiredCount},{arrivalCount / wall:F2},{acquiredCount / wall:F2}"));
            }
        }
    }

    private static async Task RecordCameraFormats(string output)
    {
        using var capture = new Windows.Media.Capture.MediaCapture();
        await capture.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
        {
            SharingMode = Windows.Media.Capture.MediaCaptureSharingMode.SharedReadOnly,
            StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video,
            MemoryPreference = Windows.Media.Capture.MediaCaptureMemoryPreference.Cpu
        });
        using var file = new StreamWriter(output);
        file.WriteLine("Source,Stream,Format,Width,Height,Subtype,NominalFps");
        int index = 0;
        foreach (var source in capture.FrameSources.Values.Where(source => source.Info.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color))
        {
            index++;
            Write("current", source.CurrentFormat);
            foreach (var format in source.SupportedFormats) Write("supported", format);

            void Write(string description, Windows.Media.Capture.Frames.MediaFrameFormat format)
            {
                var rate = format.FrameRate;
                double fps = rate.Denominator == 0 ? 0 : rate.Numerator / (double)rate.Denominator;
                file.WriteLine(FormattableString.Invariant($"{index},{source.Info.MediaStreamType},{description},{format.VideoFormat.Width},{format.VideoFormat.Height},{format.Subtype},{fps:F2}"));
            }
        }
    }

    private static async Task RecordCamera(object tray, string output)
    {
        var probe = (Task)Type("IslandCamera").GetMethod("DevicesAsync", Members)!.Invoke(null, null)!;
        await probe;
        var devices = (Array)probe.GetType().GetProperty("Result")!.GetValue(probe)!;
        if (devices.Length == 0) throw new InvalidOperationException("No enabled video capture device.");
        var snapshot = Field(tray, "settings");
        var settings = snapshot.GetType();
        var read = System.Linq.Expressions.Expression.Lambda(typeof(Func<>).MakeGenericType(settings),
            System.Linq.Expressions.Expression.Constant(snapshot)).Compile();
        var save = System.Linq.Expressions.Expression.Lambda(typeof(Action<>).MakeGenericType(settings),
            System.Linq.Expressions.Expression.Empty(), System.Linq.Expressions.Expression.Parameter(settings)).Compile();
        var camera = (FrameworkElement)Activator.CreateInstance(Type("IslandCameraPage"), Members, null, [read, save], null)!;
        var host = new Window { Width = 460, Height = 350, Title = "Dako camera benchmark", Content = camera, ShowInTaskbar = false };
        using var process = Process.GetCurrentProcess();
        using var file = new StreamWriter(output) { AutoFlush = true };
        file.WriteLine("State,WallSeconds,Frames,FrameRate,ProcessCpuSeconds,FirstFrameMs,SourceFrames");
        try
        {
            host.Show();
            Call(camera, "Activate");
            var capture = (Button)Field(camera, "CaptureToggle");
            var preview = (Image)Field(camera, "Preview");
            var status = (TextBlock)Field(camera, "StatusText");
            using var ready = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!capture.IsEnabled) await Task.Delay(25, ready.Token);
            var first = await StartPreview();
            int frames = 0;
            int arrivals = 0;
            var session = Field(camera, "camera");
            var handler = (Action)(() => Interlocked.Increment(ref arrivals));
            session.GetType().GetEvent("FrameAvailable", Members)!.GetAddMethod(true)!.Invoke(session, [handler]);
            preview.Source.Changed += (_, _) => frames++;
            await Sample("visible", first);
            host.Hide();
            if (OptionalField(camera, "camera") is not null) throw new InvalidOperationException("Camera reader stayed active while hidden.");
            await Sample("hidden", null);
            host.Show();
            var resume = await StartPreview();
            file.WriteLine(FormattableString.Invariant($"resumed,,,,,{resume:F3},"));

            async Task<double> StartPreview()
            {
                long started = Stopwatch.GetTimestamp();
                capture.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                while (preview.Source is null && OptionalField(camera, "camera") is not null)
                    await Task.Delay(16, timeout.Token);
                if (preview.Source is null) throw new InvalidOperationException(status.Text);
                return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }

            async Task Sample(string state, double? latency)
            {
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                long started = Stopwatch.GetTimestamp();
                int before = frames;
                int arrived = Volatile.Read(ref arrivals);
                await Task.Delay(TimeSpan.FromSeconds(30));
                var wall = Stopwatch.GetElapsedTime(started).TotalSeconds;
                int count = frames - before;
                process.Refresh();
                file.WriteLine(FormattableString.Invariant($"{state},{wall:F3},{count},{count / wall:F2},{(process.TotalProcessorTime - cpu).TotalSeconds:F3},{latency:F3},{Volatile.Read(ref arrivals) - arrived}"));
            }
        }
        finally { Call(camera, "Deactivate"); host.Close(); }
    }

    private static async Task RecordTiling(string output, string profile)
    {
        string ready = Path.Combine(profile, "tiling-source.hwnd");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { WindowStyle = ProcessWindowStyle.Hidden };
        start.ArgumentList.Add("tile-source");
        start.ArgumentList.Add(ready);
        using var source = Process.Start(start) ?? throw new InvalidOperationException("Could not start the tiling source.");
        var previewMotion = Type("Theme.Environment").GetMethod("PreviewMotion", Members)!;
        previewMotion.Invoke(null, [Enum.Parse(Type("Motion.MotionLevel"), "Full")]);
        try
        {
            long handle = 0;
            using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!File.Exists(ready) || !long.TryParse(File.ReadAllText(ready), out handle)) await Task.Delay(50, startup.Token);
            using var motion = Create("WindowTilingMotion");
            var hwnd = new IntPtr(handle);
            var boundsMethod = Type("WindowService").GetMethod("Bounds", Members)!;
            var fullscreenMethod = Type("WindowService").GetMethod("IsFullscreen", Members)!;
            System.Drawing.Rectangle Bounds() => (System.Drawing.Rectangle)boundsMethod.Invoke(null, [hwnd])!;
            var initial = Bounds();
            var left = new System.Drawing.Rectangle(initial.X, initial.Y, 330, 450);
            var right = new System.Drawing.Rectangle(initial.X + 450, initial.Y - 60, 440, 540);
            using var file = new StreamWriter(output) { AutoFlush = true };
            file.WriteLine("Leg,Kind,PositionUpdates,FlightMs,PositionIntervalP50Ms,PositionIntervalP95Ms,MaxFinalEdgeErrorPx");
            for (int leg = 0; leg <= 10; leg++)
            {
                await Task.Delay(180);
                using var shellReady = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                while ((bool)fullscreenMethod.Invoke(null, [hwnd, true])!) await Task.Delay(70, shellReady.Token);
                long trigger = Stopwatch.GetTimestamp();
                bool chained = leg == 10;
                var target = leg % 2 == 0 ? right : left;
                bool placed = Call(motion, "Place", hwnd, target, true) is true;
                if (!placed || OptionalField(motion, "flight") is not Window cover)
                    throw new InvalidOperationException($"Tiling did not start a thumbnail flight (placed: {placed}, source: {Bounds()}).");
                var updates = new List<long>(64);
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var hook = new HwndSourceHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) =>
                {
                    if (message == 0x0047) updates.Add(Stopwatch.GetTimestamp());
                    return IntPtr.Zero;
                });
                HwndSource.FromHwnd(new WindowInteropHelper(cover).Handle).AddHook(hook);
                cover.Closed += (_, _) => closed.TrySetResult();
                if (chained)
                {
                    await Task.Delay(70);
                    target = new System.Drawing.Rectangle(right.X + 100, right.Y + 190, 350, 320);
                    if (Call(motion, "Place", hwnd, target, true) is not true || !ReferenceEquals(OptionalField(motion, "flight"), cover))
                        throw new InvalidOperationException("Retargeting did not reuse the running thumbnail cover.");
                }
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
                var actual = Bounds();
                int maxError = Math.Max(Math.Max(Math.Abs(actual.Left - target.Left), Math.Abs(actual.Top - target.Top)),
                    Math.Max(Math.Abs(actual.Right - target.Right), Math.Abs(actual.Bottom - target.Bottom)));
                var intervals = updates.Zip(updates.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds).Order().ToArray();
                double Percentile(double fraction) => intervals.Length == 0 ? double.NaN : intervals[(int)Math.Ceiling(intervals.Length * fraction) - 1];
                file.WriteLine(FormattableString.Invariant($"{leg + 1},{(chained ? "chained" : "single")},{updates.Count},{Stopwatch.GetElapsedTime(trigger).TotalMilliseconds:F3},{Percentile(.5):F3},{Percentile(.95):F3},{maxError}"));
                if (maxError > 2) throw new InvalidOperationException("The source window finished outside the requested tiling bounds.");
            }
        }
        finally { previewMotion.Invoke(null, [null]); if (!source.HasExited) source.Kill(); }
    }

    private static async Task<MediaPlayer> StartAudio(string profile)
    {
        string path = Path.Combine(profile, "tone.wav");
        const int sampleRate = 16000, samples = sampleRate * 4;
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + samples * 2);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                double t = i / (double)sampleRate;
                writer.Write((short)((Math.Sin(2 * Math.PI * 220 * t) + Math.Sin(2 * Math.PI * 443 * t)) *
                    (450 + 300 * Math.Sin(2 * Math.PI * 2 * t))));
            }
        }
        var item = new MediaPlaybackItem(Windows.Media.Core.MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(path)));
        var info = item.GetDisplayProperties();
        info.Type = Windows.Media.MediaPlaybackType.Music;
        info.MusicProperties.Title = "Dako benchmark tone";
        item.ApplyDisplayProperties(info);
        var player = new MediaPlayer { Source = item, IsLoopingEnabled = true, Volume = .1 };
        player.Play();
        return player;
    }

    private static Type Type(string name) => dako.GetType("Dako." + name, throwOnError: true)!;
    private static IDisposable Create(string name, params object[] args) =>
        (IDisposable)Activator.CreateInstance(Type(name), Members & ~BindingFlags.Static, null, args, null)!;
    private static object? OptionalField(object target, string name) => target.GetType().GetField(name, Members)?.GetValue(target);
    private static object Field(object target, string name) => OptionalField(target, name)
        ?? throw new InvalidOperationException($"{target.GetType().Name}.{name} is unavailable.");
    private static object? Call(object instance, string method, params object[] args) =>
        instance.GetType().GetMethod(method, Members)!.Invoke(instance, args);
}
