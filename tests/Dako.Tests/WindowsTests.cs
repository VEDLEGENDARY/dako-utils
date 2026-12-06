using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Threading;
using Dako.Controls;
using Dako.ControlCenter;
using Dako.Icons;
using Dako.MenuBar;
using Dako.MenuPanel;
using Dako.Motion;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Win32;
using Windows.Win32.Foundation;
using Xunit.Abstractions;

namespace Dako.Tests;

public sealed class WindowsTests(ITestOutputHelper output)
{
    [Fact]
    public async Task GalleryLoadsAndChangingThemesUpdatesItsSurface()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    using var scheduler = new UiScheduler();
                    using var theme = new Dako.Theme.ThemeService(app);
                    var gallery = new Dako.Controls.ComponentGallery(theme) { Width = 820, Height = 600 };
                    gallery.Measure(new Size(820, 600));
                    gallery.Arrange(new Rect(0, 0, 820, 600));
                    theme.Preview(1);
                    var dark = (SolidColorBrush)gallery.FindResource("Glass.PlateSolid");
                    var darkMenu = (SolidColorBrush)new SurfaceContextMenu().Background;
                    theme.Preview(2);
                    var light = (SolidColorBrush)gallery.FindResource("Glass.PlateSolid");
                    Assert.True(light.Color.R > dark.Color.R);
                    Assert.True(((SolidColorBrush)new SurfaceContextMenu().Background).Color.R > darkMenu.Color.R);
                    theme.Preview(3);
                    Assert.Equal(Colors.Black, ((SolidColorBrush)gallery.FindResource("Glass.PlateSolid")).Color);
                    Assert.Equal(Colors.White, ((SolidColorBrush)gallery.FindResource("Label.Tertiary")).Color);
                    Assert.Equal(Colors.Yellow, ((SolidColorBrush)gallery.FindResource("Accent")).Color);
                    var menu = new SurfaceContextMenu();
                    var choice = new MenuItem { Header = "Fixture option", IsCheckable = true };
                    menu.Items.Add(choice);
                    menu.Measure(new Size(360, 420));
                    Assert.Equal(Colors.Black, ((SolidColorBrush)menu.Background).Color);
                    Assert.Equal(Colors.White, ((SolidColorBrush)choice.Foreground).Color);
                    choice.ApplyTemplate();
                    var check = Assert.IsType<TextBlock>(choice.Template.FindName("Check", choice));
                    Assert.Equal(Visibility.Collapsed, check.Visibility);
                    choice.IsChecked = true;
                    Assert.Equal(Visibility.Visible, check.Visibility);
                    Assert.Equal(32, choice.MinHeight);
                    CheckMotionModes(gallery);
                    CheckTrayGaugePalette(theme);
                    await CheckIslandActivityColorsAsync(theme);
                    CheckPeakMeterRetainsItsRail();
                    MotionVisualChecks.Verify(theme);
                    CheckDisplayProjection();
                    CheckCalendarCellReuse();
                    await CheckCalendarRingMotionAsync(theme);
                    CheckCommandHighContrast();
                    CheckKeyedPresentation();
                    CheckDesktopSettings(theme);
                    CheckSettingsRows();
                    CheckInputSettings();
                    CheckQuitProtectionSettings();
                    CheckQuitHoldRingMotion(theme);
                    CheckBluetoothSleepSettings();
                    CheckCaptureCrop();
                    CheckCapturePixelNudges();
                    CheckCaptureLoupeReusesBitmap();
                    CheckFirstRunChoices();
                    CheckSharedTaskProgress();
                    CheckSnippetEditor();
                    CheckIslandPages();
                    CheckConstrainedTopBarLayout();
                    CheckIslandWindowPlacement();
                    CheckIslandShape();
                    CheckIslandAgentWidth();
                    CheckTrayCardAccessibility();
                    CheckKeepAwakeDeadline();
                    await CheckBrightnessDebounceAsync();
                    CheckTimerAndDownloads();
                    await CheckCalendarPageAsync();
                    MeasureHeadlessLayouts();
                    await MeasureClipboardPersistenceAsync();
                    await CheckClipboardSaveWarningAsync();
                    await CheckClipboardWriteWarningAsync();
                    await CheckRecordingPresenceWithDialogAsync(theme);
                    CheckRecordingMicrophoneCadence();
                    CheckPermissionGuideLifetime();
                    await CheckSpeedGaugeLifetimeAsync();
                    completion.SetResult();
                }
                catch (Exception error) { completion.SetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.ApplicationIdle); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }

    private static void CheckSettingsRows()
    {
        int selected = 2;
        var label = ShellStrings.Text("ClipboardAutoClear");
        var combo = Assert.IsType<ComboBox>(SettingsSchema.Rows(
            SettingsSchema.Choice(label, new[] { 1, 2, 3 }, selected, value => $"{value}", value => selected = value)));
        Assert.Equal(1, combo.SelectedIndex);
        Assert.Equal(label, AutomationProperties.GetName(combo));
        Assert.Equal(label, SettingsSchema.Title(combo));
        combo.SelectedIndex = 2;
        Assert.Equal(3, selected);
        int attempts = 0;
        var rejected = Assert.IsType<ComboBox>(SettingsSchema.Rows(
            SettingsSchema.Choice(label, new[] { 1, 2 }, 1, value => $"{value}", _ => attempts++, () => 1)));
        rejected.SelectedIndex = 1;
        Assert.Equal(0, rejected.SelectedIndex);
        Assert.Equal(1, attempts);

        var segments = Assert.IsType<SegmentedControl>(SettingsSchema.Rows(
            SettingsSchema.Segmented("Preview", ["System drive usage"], 0, _ => { }, _ => "Disk")));
        var segment = Assert.IsType<ListBoxItem>(Assert.Single(segments.Items.Cast<object>()));
        Assert.Equal("Disk", segment.Content);
        Assert.Equal("System drive usage", AutomationProperties.GetName(segment));

        var preview = Assert.IsType<Card>(FeaturePreview.TrayGauge(TrayMetric.Cpu, "CPU", 35));
        var image = Assert.Single(Assert.IsType<StackPanel>(preview.Child).Children.OfType<Image>());
        Assert.True(Assert.IsAssignableFrom<BitmapSource>(image.Source).IsFrozen);
        var off = Assert.IsType<Card>(FeaturePreview.TrayGauge(TrayMetric.Off, "Off", 0));
        Assert.Empty(Assert.IsType<StackPanel>(off.Child).Children.OfType<Image>());

        var monitorSettings = new AppSettings { MonitorTrayMetric = TrayMetric.Off };
        int saves = 0;
        using var monitor = new SystemMonitorFeature(() => monitorSettings,
            value => { monitorSettings = value; saves++; }, (_, _) => { }, _ => { });
        var monitorView = Assert.IsType<StackPanel>(monitor.SettingsView);
        var monitorRows = monitorView.Children.OfType<StackPanel>().SelectMany(panel => panel.Children.Cast<UIElement>()).ToArray();
        var samplePicker = Assert.Single(monitorRows.OfType<SegmentedControl>());
        var livePicker = Assert.Single(monitorRows.OfType<ComboBox>(), picker =>
            SettingsSchema.Title(picker) == ShellStrings.Text("MonitorTrayGauge"));
        samplePicker.SelectedIndex = (int)TrayMetric.Battery;
        Assert.Equal(0, saves);
        Assert.Equal(TrayMetric.Off, monitorSettings.MonitorTrayMetric);
        livePicker.SelectedIndex = (int)TrayMetric.Cpu;
        Assert.Equal(1, saves);
        Assert.Equal(TrayMetric.Cpu, monitorSettings.MonitorTrayMetric);

        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            var row = SettingsSchema.Rows(SettingsSchema.Action(ShellStrings.Text("IslandHoverDelay"), () => { },
                keywords: ShellStrings.Text("IslandCloseDelay")));
            Assert.True(SettingsFrame.Matches(row, SettingsSchema.Title(row)!, "POINTEUR"));
            var body = new ScrollViewer { Content = row };
            var pane = Assert.IsType<DockPanel>(SettingsFrame.FeatureBody(body));
            var searchArea = Assert.IsType<StackPanel>(pane.Children[0]);
            var search = Assert.IsType<SearchField>(searchArea.Children[0]);
            var matches = Assert.IsType<ListBox>(searchArea.Children[1]);
            body.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            try
            {
                search.Editor.Text = "pointeur";
                Assert.Single(matches.Items);
                body.Content = SettingsSchema.Rows(SettingsSchema.Info(ShellStrings.Text("IslandDisplay")));
                Assert.Empty(matches.Items);
            }
            finally { body.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previousCulture; }
    }

    private static void CheckPeakMeterRetainsItsRail()
    {
        var meter = new PeakMeter { Width = 80, Height = 8 };
        meter.Measure(new Size(80, 8));
        meter.Arrange(new Rect(0, 0, 80, 8));
        var empty = Pixels();
        meter.Set(.5);
        var half = Pixels();
        Assert.NotEqual(Pixel(empty, 20), Pixel(half, 20));
        Assert.Equal(Pixel(empty, 60), Pixel(half, 60));
        meter.Set(0);
        Assert.Equal(empty, Pixels());

        byte[] Pixels()
        {
            var bitmap = new RenderTargetBitmap(80, 8, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(meter);
            var bytes = new byte[80 * 8 * 4];
            bitmap.CopyPixels(bytes, 80 * 4, 0);
            return bytes;
        }

        static int Pixel(byte[] pixels, int x) => BitConverter.ToInt32(pixels, (4 * 80 + x) * 4);
    }

    private static void CheckTrayGaugePalette(Dako.Theme.ThemeService theme)
    {
        try
        {
            var palettes = new List<(Color Plate, Color Fill)>();
            foreach (int appearance in new[] { 1, 2, 3 })
            {
                theme.Preview(appearance);
                var colors = SystemMonitorFeature.TrayGaugeColors();
                palettes.Add(colors);
                using var icon = SystemMonitorFeature.CreateTrayGauge(80, colors);
                using var bitmap = icon.ToBitmap();
                Assert.Equal(Packed(colors.Plate), bitmap.GetPixel(5, 16).ToArgb());
                Assert.Equal(Packed(colors.Fill), bitmap.GetPixel(16, 16).ToArgb());
                double plate = Luminance(colors.Plate), fill = Luminance(colors.Fill);
                Assert.True((Math.Max(plate, fill) + .05) / (Math.Min(plate, fill) + .05) >= 4.5);
            }
            Assert.NotEqual(palettes[0].Plate, palettes[1].Plate);
            Assert.NotEqual(palettes[0].Fill, palettes[1].Fill);
            Assert.Equal((Colors.Black, Colors.White), palettes[2]);
        }
        finally { theme.Preview(3); }

        static int Packed(Color color) => color.A << 24 | color.R << 16 | color.G << 8 | color.B;
        static double Luminance(Color color) => .2126 * color.ScR + .7152 * color.ScG + .0722 * color.ScB;
    }

    private static async Task CheckIslandActivityColorsAsync(Dako.Theme.ThemeService theme)
    {
        var now = new DateTime(2026, 12, 2, 14, 0, 0);
        var item = new IslandAppointment(now.AddHours(-1), now.AddHours(1), false, "Event", now.Date)
            { CalendarColor = Colors.Magenta };
        theme.Preview(2);
        var calendar = new IslandCalendarCard(item, now, false, () => { });
        var sample = Assert.IsType<Card>(FeaturePreview.TrayGauge(TrayMetric.Cpu, "CPU", 40));
        var image = Assert.Single(Assert.IsType<StackPanel>(sample.Child).Children.OfType<Image>());
        var content = new StackPanel { Children = { calendar, sample } };
        var host = new Window { Content = content, Width = 280, Height = 220, ShowInTaskbar = false };
        host.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            var accent = Assert.IsType<Border>(calendar.FindName("CalendarColor"));
            Assert.Equal(Colors.Magenta, Assert.IsType<SolidColorBrush>(accent.Background).Color);
            var ordinaryClock = Assert.IsType<SolidColorBrush>(IslandCompactCalendar.ClockInk(true)).Color;
            var light = image.Source;
            theme.Preview(1);
            Assert.NotSame(light, image.Source);

            theme.Preview(3);
            Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(calendar.Background).Color);
            Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(accent.Background).Color);
            var contrastClock = Assert.IsType<SolidColorBrush>(IslandCompactCalendar.ClockInk(true)).Color;
            Assert.Equal(Colors.White, contrastClock);
            Assert.NotEqual(ordinaryClock, contrastClock);
            var contrast = image.Source;
            host.Hide();
            theme.Preview(2);
            Assert.Same(contrast, image.Source);
            host.Show();
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            Assert.NotSame(contrast, image.Source);
            Assert.Equal(Colors.Magenta, Assert.IsType<SolidColorBrush>(accent.Background).Color);
        }
        finally { host.Close(); theme.Preview(3); }
    }

    private static void CheckCaptureCrop()
    {
        const int width = 10, height = 9, pixelSize = 4;
        var source = Enumerable.Range(0, width * height * pixelSize).Select(i => (byte)(i * 17)).ToArray();
        var bitmap = BitmapSource.Create(width, height, 144, 144, PixelFormats.Bgra32, null, source, width * pixelSize);
        var region = new Int32Rect(2, 1, 6, 7);
        var crop = CaptureSelection.Crop(bitmap, region, new System.Drawing.Point(-1920, -1080));
        Assert.Equal(new System.Drawing.Rectangle(-1918, -1079, 6, 7), crop.Pixels);
        var actual = new byte[region.Width * region.Height * pixelSize];
        crop.Image.CopyPixels(actual, region.Width * pixelSize, 0);
        var expected = Enumerable.Range(region.Y, region.Height)
            .SelectMany(row => source.Skip((row * width + region.X) * pixelSize).Take(region.Width * pixelSize));
        Assert.Equal(expected, actual);
    }

    private static void CheckCapturePixelNudges()
    {
        var physical = new System.Drawing.Rectangle(-3840, -80, 3840, 2160);
        var viewport = new Size(2560, 1440);
        var root = new Grid();
        var guide = new Canvas();
        var box = new System.Windows.Shapes.Rectangle();
        root.Children.Add(guide);
        guide.Children.Add(box);
        var selection = new CaptureRegion(root, guide, box, physical, _ => { });
        root.Measure(viewport);
        root.Arrange(new Rect(viewport));

        Assert.True(selection.Nudge(System.Windows.Input.Key.Right, resize: false));
        Assert.True(selection.Nudge(System.Windows.Input.Key.Down, resize: false));
        Assert.Equal(new Int32Rect(1441, 811, 960, 540), SelectedPixels());
        Assert.True(selection.Nudge(System.Windows.Input.Key.Right, resize: true));
        Assert.True(selection.Nudge(System.Windows.Input.Key.Up, resize: true));
        Assert.Equal(new Int32Rect(1441, 811, 961, 539), SelectedPixels());
        Assert.False(selection.Nudge(System.Windows.Input.Key.Escape, resize: false));
        Assert.Equal(new Int32Rect(15, 15, 16, 16), CaptureSelection.ToPixels(new Rect(10.1, 10.1, 10, 10), viewport, physical.Size));

        Int32Rect SelectedPixels() => CaptureSelection.ToPixels(
            new Rect(Canvas.GetLeft(box), Canvas.GetTop(box), box.Width, box.Height), viewport, physical.Size);
    }

    private static void CheckCaptureLoupeReusesBitmap()
    {
        const int width = 16, height = 12;
        var raw = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int pixel = (y * width + x) * 4;
                raw[pixel] = (byte)(x * 4);
                raw[pixel + 1] = (byte)(y * 8);
                raw[pixel + 2] = 0x32;
                raw[pixel + 3] = 255;
            }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, raw, width * 4);
        var guide = new Canvas();
        var move = CaptureSelection.MakeMagnifier(guide, source);
        var panel = Assert.Single(guide.Children.OfType<StackPanel>());
        var image = Assert.Single(Assert.IsType<Canvas>(panel.Children[0]).Children.OfType<Image>());
        var sample = Assert.IsType<WriteableBitmap>(image.Source);
        move(new Point(8, 6), width, height);
        Assert.Equal(new byte[] { 32, 48, 0x32, 255 }, Pixel(5, 5));
        Assert.Equal(255, Pixel(0, 0)[3]);
        move(new Point(0, 0), width, height);
        Assert.Same(sample, image.Source);
        Assert.Equal(new byte[] { 0, 0, 0x32, 255 }, Pixel(5, 5));
        Assert.Equal(0, Pixel(0, 0)[3]);
        Assert.Equal("#320000", Assert.IsType<TextBlock>(panel.Children[1]).Text);
        move(new Point(15, 11), width, height);
        Assert.Same(sample, image.Source);
        Assert.Equal(new byte[] { 60, 88, 0x32, 255 }, Pixel(5, 5));
        Assert.Equal(0, Pixel(10, 10)[3]);

        byte[] Pixel(int x, int y)
        {
            var bytes = new byte[4];
            sample.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
            return bytes;
        }
    }

    private static void CheckPermissionGuideLifetime()
    {
        int polls = 0, changes = 0;
        bool access = false, closed = false;
        var pending = new Queue<GuideCallback>();
        var guide = PermissionGuide.Show(Capability.Camera, () =>
        {
            polls++;
            return access;
        }, (delay, action) =>
        {
            var callback = new GuideCallback(delay, action);
            pending.Enqueue(callback);
            return callback;
        });
        guide.Closed += (_, _) => closed = true;
        PermissionGuide.AccessChanged += OnAccessChanged;
        try
        {
            Assert.False(guide.ShowActivated);
            guide.Hide();
            pending.Dequeue().Run();
            Assert.Equal(0, polls);
            Assert.Empty(pending);
            guide.Show();
            var denied = pending.Dequeue();
            Assert.Equal(TimeSpan.FromSeconds(1), denied.Delay);
            denied.Run();
            Assert.Equal(1, polls);
            Assert.Equal(0, changes);
            Assert.False(closed);
            access = true;
            pending.Dequeue().Run();
            Assert.Equal(2, polls);
            Assert.Equal(1, changes);
            Assert.False(closed);
            var dismissal = pending.Dequeue();
            Assert.Equal(Tokens.PanelFade.TimeSpan * 3, dismissal.Delay);
            dismissal.Run();
            Assert.True(closed);
            Assert.Empty(pending);
        }
        finally
        {
            PermissionGuide.AccessChanged -= OnAccessChanged;
            if (!closed) guide.Close();
        }

        void OnAccessChanged() => changes++;
    }

    private sealed class GuideCallback(TimeSpan delay, Action action) : IDisposable
    {
        private Action? pending = action;
        internal TimeSpan Delay { get; } = delay;
        internal void Run()
        {
            var next = pending;
            Dispose();
            next?.Invoke();
        }
        public void Dispose() => pending = null;
    }

    private static void CheckBluetoothSleepSettings()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (string locale in new[] { "en", "de", "es", "fr" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
                var view = Assert.IsType<StackPanel>(new BluetoothSleepFeature(() => new AppSettings(), _ => { }).SettingsView);
                var toggle = Assert.IsType<Toggle>(view.Children[0]);
                var status = Assert.IsType<TextBlock>(view.Children[1]);
                var refresh = Assert.IsType<Button>(view.Children[2]);
                Assert.Equal(ShellStrings.Text("BluetoothSleepToggle"), AutomationProperties.GetName(toggle));
                Assert.Equal(ShellStrings.Text("BluetoothSleepRefresh"), SettingsSchema.Title(refresh));
                Assert.Equal(ShellStrings.Text("BluetoothSleepDisabled"), status.Text);
                Assert.NotEqual("BluetoothSleepDisabled", status.Text);
            }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
    }

    private static async Task CheckSpeedGaugeLifetimeAsync()
    {
        var clock = new Dako.Core.FrameClock(_ => { }, _ => { });
        using var overrideClock = MotionClock.UseDeterministicClock(clock);
        using var client = new System.Net.Http.HttpClient(new SpeedFixture());
        using var speed = new NetworkSpeedTest(client, sampleSeconds: 1, downloadBytes: 16, uploadBytes: 16);
        var window = new Window { Content = new IslandSpeedTestCard(speed), Width = 320, Height = 240, ShowInTaskbar = false };
        window.Show();
        try
        {
            Assert.Equal(0, clock.ClientCount);
            var run = speed.StartAsync();
            Assert.Equal(SpeedPhase.Download, speed.Phase);
            Assert.True(clock.ClientCount > 0);
            window.Hide();
            Assert.Equal(0, clock.ClientCount);
            window.Show();
            Assert.True(clock.ClientCount > 0);
            window.Hide();
            speed.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(0, clock.ClientCount);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void ChainedTilingStartsFromTheDisplayedFlightAndKeepsMovingInTheSameDirection()
    {
        var origin = new System.Drawing.Rectangle(100, 100, 900, 780);
        var half = new System.Drawing.Rectangle(1000, 0, 900, 1080);
        var quarter = new System.Drawing.Rectangle(50, 550, 950, 530);
        var first = new WindowTilingMotion.FlightPath(origin, half);
        const double turn = .04;
        var midpoint = first.Bounds(turn);
        var next = first.Retarget(turn, quarter);
        Assert.Equal(midpoint, next.Bounds(0));
        Assert.True(next.Bounds(.002).X > midpoint.X);
        Assert.True(next.Bounds(.002).Y < midpoint.Y);
        Assert.InRange(Math.Abs(next.Bounds(next.Duration).X - quarter.X), 0, 1);
        Assert.Equal(quarter, next.Target);
    }

    [Fact]
    public void TilingCrossesCoveredMonitorEdgesAndFallsBackAcrossGaps()
    {
        var left = new System.Drawing.Rectangle(-1920, 0, 1920, 1080);
        var right = new System.Drawing.Rectangle(0, 0, 2560, 1440);
        var from = new System.Drawing.Rectangle(-1400, 100, 800, 750);
        var target = new System.Drawing.Rectangle(100, 150, 1000, 800);
        Assert.True(WindowTilingMotion.CoversFlight(from, target, left, right));
        Assert.True(WindowTilingMotion.CoversFlight(target, from, right, left));
        Assert.False(WindowTilingMotion.CoversFlight(from, target, left, new System.Drawing.Rectangle(50, 0, 2560, 1440)));
        Assert.False(WindowTilingMotion.CoversFlight(from, target with { Y = 550 }, left, right));

        var above = new System.Drawing.Rectangle(0, -1080, 1920, 1080);
        var high = new System.Drawing.Rectangle(500, -950, 800, 500);
        Assert.True(WindowTilingMotion.CoversFlight(high, target, above, right));
        Assert.False(WindowTilingMotion.CoversFlight(from, high, left, above));
    }

    [Fact]
    public void LevelHudUsesDistinctZeroLowAndHighGlyphs()
    {
        Assert.Equal(Icon.Mute, LevelHudView.GlyphFor(LevelKind.Volume, 0));
        Assert.Equal(Icon.SoundLow, LevelHudView.GlyphFor(LevelKind.Volume, 1));
        Assert.Equal(Icon.Sound, LevelHudView.GlyphFor(LevelKind.Volume, 45));
        Assert.Equal(Icon.Moon, LevelHudView.GlyphFor(LevelKind.Brightness, 0));
        Assert.Equal(Icon.BrightnessLow, LevelHudView.GlyphFor(LevelKind.Brightness, 44));
        Assert.Equal(Icon.Sun, LevelHudView.GlyphFor(LevelKind.Brightness, 100));
    }

    [Theory]
    [InlineData("Latency")]
    [InlineData("Download")]
    [InlineData("Upload")]
    public async Task SpeedTestCancelsInEachActivePhase(string phase)
    {
        using var client = new System.Net.Http.HttpClient(new SpeedFixture());
        using var speed = new NetworkSpeedTest(client, sampleSeconds: .025, downloadBytes: 16, uploadBytes: 16);
        var cancelAt = Enum.Parse<SpeedPhase>(phase);
        bool reached = false;
        speed.Changed += () =>
        {
            if (speed.Phase != cancelAt) return;
            reached = true;
            speed.Cancel();
        };
        await speed.StartAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(reached);
        Assert.Equal(SpeedPhase.Idle, speed.Phase);
        Assert.False(speed.Running);
    }

    private sealed class SpeedFixture : System.Net.Http.HttpMessageHandler
    {
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            // Keep downloads active until the short sample window ends.
            if (request.RequestUri?.Query == "?bytes=16") await Task.Delay(5, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.ByteArrayContent(new byte[16]) };
        }
    }

    private static async Task CheckRecordingPresenceWithDialogAsync(Dako.Theme.ThemeService theme)
    {
        theme.Preview(1);
        try
        {
            foreach (var level in Enum.GetValues<MotionLevel>())
            {
                Dako.Theme.Environment.PreviewMotion(level);
                var presence = new RecordingPresence(() => { });
                var elapsed = TimeSpan.Zero;
                presence.Attach(() => elapsed, null);
                var owner = new Window { Content = presence, Width = 200, Height = 80, ShowInTaskbar = false };
                owner.Show();
                try
                {
                    var rolling = Assert.Single(presence.Children.OfType<RollingText>());
                    var pending = DakoDialogs.Confirm(owner, "Recording fixture", "Confirm fixture");
                    Assert.False(pending.IsCompleted);
                    var sheet = Assert.Single(owner.OwnedWindows.OfType<Window>());
                    elapsed = TimeSpan.FromSeconds(5);
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    while (AutomationProperties.GetName(rolling) != "0:05") await Task.Delay(16, timeout.Token);
                    Assert.False(pending.IsCompleted);
                    sheet.Close();
                    Assert.False(await pending);
                    Assert.True(owner.IsEnabled);
                }
                finally { owner.Close(); }
            }
        }
        finally
        {
            Dako.Theme.Environment.PreviewMotion(null);
            theme.Preview(3);
        }
    }

    private static void CheckRecordingMicrophoneCadence()
    {
        Action<TimeSpan>? advance = null;
        var clock = new Dako.Core.FrameClock(callback => advance = callback, _ => advance = null);
        using var overrideClock = MotionClock.UseDeterministicClock(clock);
        int sampled = 0;
        var presence = new RecordingPresence(() => { });
        presence.Attach(() => TimeSpan.Zero, () => { sampled++; return 0; });
        var host = new Window { Content = presence, Width = 220, Height = 100, ShowInTaskbar = false };
        host.Show();
        try
        {
            sampled = 0;
            for (int frame = 0; frame < 120; frame++)
                advance?.Invoke(TimeSpan.FromSeconds(frame / 120d));
            Assert.InRange(sampled, 29, 31);
            host.Hide();
            Assert.Equal(0, clock.ClientCount);
        }
        finally { host.Close(); }
    }

    private static void CheckMotionModes(ComponentGallery gallery)
    {
        Assert.Equal(MotionLevel.Off, Dako.Theme.Environment.ResolveMotion(MotionLevel.Full, windowsAnimation: false));
        Assert.Equal(MotionLevel.Calm, Dako.Theme.Environment.ResolveMotion(MotionLevel.Calm, windowsAnimation: true));
        Assert.Equal(Tokens.Glide, gallery.FindResource("Motion.Glide"));
        var animated = new SpringDriver(0, Tokens.Tap, _ => { });
        try
        {
            gallery.MotionModes.SelectedItem = MotionLevel.Full;
            animated.To(1);
            Assert.Equal(1, MotionClock.Current.SubscriptionCount);
            gallery.MotionModes.SelectedItem = MotionLevel.Calm;
            animated.To(1);
            Assert.Equal(1, animated.Value);
            Assert.Equal(0, MotionClock.Current.SubscriptionCount);
            gallery.MotionModes.SelectedItem = MotionLevel.Off;
            var toggle = new Toggle { IsChecked = true };
            toggle.ApplyTemplate();
            toggle.Measure(new Size(180, 32));
            toggle.Arrange(new Rect(0, 0, 180, 32));
            var track = Assert.IsType<Border>(toggle.Template.FindName("Fill", toggle));
            Assert.Equal(Tokens.SmallFade, gallery.FindResource("Motion.SmallFade"));
            Assert.Equal(Colors.Yellow, Assert.IsType<SolidColorBrush>(track.Background).Color);
            toggle.IsChecked = false;
            Assert.Equal(((SolidColorBrush)gallery.FindResource("Fill.Control")).Color,
                Assert.IsType<SolidColorBrush>(track.Background).Color);
            var glyph = new IconMorph { Symbol = Icon.Mute };
            glyph.Symbol = Icon.Sound;
            var number = new RollingText();
            number.Update("09:30", false);
            number.Update("09:31", false);
            Assert.Equal("09:31", number.Text);
            Assert.Equal(32, new ModuleSlider().MinHeight);
            Assert.Equal(0, MotionClock.Current.SubscriptionCount);
        }
        finally
        {
            animated.Dispose();
            Dako.Theme.Environment.PreviewMotion(null);
        }
    }

    private static void CheckCommandHighContrast()
    {
        var view = new CommandBarView(false);
        view.Measure(new Size(560, 420));
        view.Arrange(new Rect(0, 0, 560, 420));
        view.Search.ApplyTemplate();
        var ink = Assert.IsType<SolidColorBrush>(view.Search.Foreground);
        Assert.Equal(Colors.White, ink.Color);
        var focusRing = Assert.IsType<SolidColorBrush>(view.TryFindResource("Focus.Stroke"));
        Assert.Equal(Colors.White, focusRing.Color);
        Assert.Equal(Colors.Yellow, Assert.IsType<SolidColorBrush>(view.TryFindResource("ShellSelection")).Color);
    }

    private static void CheckCalendarCellReuse()
    {
        var calendar = new IslandCalendarMonthGrid(_ => { });
        var day = new DateTime(2026, 12, 2);
        calendar.Update(day, day, day, [], 175);
        var prior = calendar.Children.OfType<Button>().ToArray();
        calendar.Update(day.AddMonths(1), day.AddMonths(1), day, [], 175);
        Assert.Equal(42, prior.Length);
        Assert.Equal(prior, calendar.Children.OfType<Button>().ToArray());

        var firstMark = new Border();
        var nextMark = new Border();
        var marks = new Grid { Children = { firstMark, nextMark } };
        var switcher = new IslandCompactMarkSwitcher(marks);
        switcher.Show(firstMark);
        Assert.Equal(1, firstMark.Opacity);
        switcher.Show(nextMark);
        Assert.Equal(0, firstMark.Opacity);
        Assert.Equal(1, nextMark.Opacity);
    }

    private static async Task CheckCalendarRingMotionAsync(Dako.Theme.ThemeService theme)
    {
        theme.Preview(1);
        var today = new DateTime(2026, 12, 2);
        try
        {
            foreach (var mode in Enum.GetValues<MotionLevel>())
            {
                Dako.Theme.Environment.PreviewMotion(mode);
                var calendar = new IslandCalendarMonthGrid(_ => { });
                calendar.Update(today, today, today, [], 175);
                var button = calendar.Children.OfType<Button>().Single(cell => Equals(cell.Tag, today));
                var number = Assert.IsType<Grid>(Assert.IsType<StackPanel>(button.Content).Children[0]);
                var ring = Assert.Single(number.Children.OfType<Border>());
                var scale = Assert.IsType<ScaleTransform>(ring.RenderTransform);
                var host = new Window { Content = calendar, Width = 320, Height = 240, ShowInTaskbar = false };
                host.Show();
                try
                {
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.Equal(mode == MotionLevel.Full && !Dako.Theme.Environment.ContrastActive, scale.HasAnimatedProperties);
                    host.Hide();
                    Assert.False(scale.HasAnimatedProperties);
                }
                finally { host.Close(); }
            }
        }
        finally { Dako.Theme.Environment.PreviewMotion(null); theme.Preview(3); }
    }

    private static void CheckDisplayProjection()
    {
        var landscape = new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var rotated = new System.Drawing.Rectangle(-1080, -840, 1080, 1920);
        var above = new System.Drawing.Rectangle(0, -900, 1600, 900);
        var extent = System.Drawing.Rectangle.Union(System.Drawing.Rectangle.Union(landscape, rotated), above);
        Size available = new(360, 145);
        Rect main = DisplayMap.Project(landscape, extent, available);
        Rect left = DisplayMap.Project(rotated, extent, available);
        Rect top = DisplayMap.Project(above, extent, available);
        Assert.True(left.Left < main.Left);
        Assert.True(left.Height > left.Width);
        Assert.InRange(Math.Abs(top.Bottom - main.Top), 0, .0001);
        Assert.Equal(rotated, WindowTilingMotion.Between(rotated, landscape, -1));
        Assert.Equal(landscape, WindowTilingMotion.Between(rotated, landscape, 2));
    }

    private static void CheckKeyedPresentation()
    {
        var list = new RichList<string, string>(value => value);
        var source = list.ItemsSource;
        var first = new string('a', 3);
        var second = new string('b', 3);
        list.Reconcile([first, second]);
        list.SelectedItem = second;
        list.Reconcile([second, first]);
        Assert.Same(source, list.ItemsSource);
        Assert.Same(second, list.Items[0]);
        Assert.Same(second, list.SelectedItem);
        list.Reconcile([second]);
        Assert.Same(second, Assert.Single(list.Items));

        var multiple = new RichList<string, string>(value => value, null, StringComparer.OrdinalIgnoreCase)
            { SelectionMode = SelectionMode.Extended };
        multiple.Reconcile(["one", "two", "three"]);
        multiple.SelectedItems.Add("one");
        multiple.SelectedItems.Add("three");
        multiple.Reconcile(["THREE", "two", "ONE"]);
        Assert.Equal(new[] { "ONE", "THREE" }, multiple.SelectedItems.Cast<string>().OrderBy(value => value));

        var retained = new string('a', 3);
        var changes = new System.Collections.ObjectModel.ObservableCollection<string> { retained, "remove", "last" };
        var removed = new List<string>();
        var inserted = new List<string>();
        KeyedRows.Update(changes, ["new", "last", "aaa"], static value => value, removing: removed.Add, inserted: inserted.Add);
        Assert.Equal(new[] { "new", "last", "aaa" }, changes);
        Assert.Same(retained, changes[2]);
        Assert.Equal("remove", Assert.Single(removed));
        Assert.Equal("new", Assert.Single(inserted));
        KeyedRows.Update(changes, ["aaa", "aaa"], static value => value);
        KeyedRows.Update(changes, ["aaa"], static value => value);
        Assert.Same(retained, Assert.Single(changes));

        var chips = new MenuCommandResult();
        chips.SetMenu("File › Save", "Ctrl+S", "sav");
        _ = new ContentControl { Content = chips, DataContext = "Inherited list item" };
        Assert.Equal(3, chips.Children.Count);

        using var center = new Dako.NotificationCenter.NotificationCenterView(() => new AppSettings(), [], () => { });
        var kind = center.GetType();
        const System.Reflection.BindingFlags access = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        kind.GetField("items", access)!.SetValue(center, new[] { new IslandNotification("Test app", "Test alert") { Id = 1 } });
        var reconcile = kind.GetMethod("RenderNotifications", access)!;
        reconcile.Invoke(center, null);
        var groups = Assert.IsType<StackPanel>(kind.GetField("notifications", access)!.GetValue(center));
        var original = Assert.Single(groups.Children);
        reconcile.Invoke(center, null);
        Assert.Same(original, Assert.Single(groups.Children));

        const string sessionText = "Private transcript test value";
        var agent = new IslandCompactAgent(166, 32, (_, _) => 4, () => { });
        var now = DateTime.UtcNow;
        agent.Update(new IslandAgentTurn(now, now, sessionText), now);
        Assert.DoesNotContain(sessionText, AutomationProperties.GetItemStatus(agent));
        Assert.DoesNotContain(sessionText, Assert.IsType<string>(agent.ToolTip));
    }

    private static async Task CheckClipboardSaveWarningAsync()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var directory = Directory.CreateDirectory(Path.Combine(temp.Path, "clipboard-items"));
        var index = Path.Combine(directory.FullName, "index.json");
        File.WriteAllText(index, "{broken");
        using var hotkeys = new HotkeyService();
        using var feature = new ClipboardFeature(hotkeys, () => new(), _ => { }, () => IntPtr.Zero,
            historyStore: new HistoryStore(path, _ => { }));
        Assert.Null(feature.SaveWarning);
        await feature.LoadHistory();
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var warnings = new HashSet<string>(StringComparer.Ordinal);
            var confirmations = new HashSet<string>(StringComparer.Ordinal);
            foreach (var language in new[] { "en", "de", "es", "fr" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
                var warning = Assert.IsType<string>(feature.SaveWarning);
                Assert.NotEqual("ClipboardHistorySaveWarning", warning);
                Assert.True(warnings.Add(warning));
                var confirmation = ShellStrings.Text("ClipboardClearUnreadConfirm");
                Assert.NotEqual("ClipboardClearUnreadConfirm", confirmation);
                Assert.True(confirmations.Add(confirmation));
            }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
        Assert.Equal("{broken", File.ReadAllText(index));
    }

    private static async Task CheckClipboardWriteWarningAsync()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        new HistoryStore(path, _ => { }).Save([TextClip("fixture")]);
        var index = Path.Combine(temp.Path, "clipboard-items", "index.json");
        using var hotkeys = new HotkeyService();
        using var feature = new ClipboardFeature(hotkeys, () => new(), _ => { }, () => IntPtr.Zero,
            historyStore: new HistoryStore(path, _ => { }));
        await feature.LoadHistory();
        Assert.Null(feature.SaveWarning);

        using (File.Open(index, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            feature.ClearHistory(() => throw new InvalidOperationException("No unread item should prompt."));
            await WaitUntil(() => feature.SaveWarning is not null);
            Assert.Equal(ShellStrings.Text("ClipboardHistoryWriteWarning"), feature.SaveWarning);
        }
        feature.ClearHistory(() => false);
        await WaitUntil(() => feature.SaveWarning is null);
        Assert.Empty(new HistoryStore(path, _ => { }).Load());

        static async Task WaitUntil(Func<bool> condition)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!condition()) await Task.Delay(25, timeout.Token);
        }
    }

    private static void CheckSharedTaskProgress()
    {
        var progress = new TaskProgress();
        var header = Assert.IsType<DockPanel>(progress.Children[0]);
        var cancel = Assert.Single(header.Children.OfType<Button>());
        var bar = Assert.Single(progress.Children.OfType<ProgressBar>());
        int canceled = 0;
        progress.Begin("Scan", () => canceled++);
        Assert.False(bar.IsIndeterminate);
        Click(cancel);
        Click(cancel);
        Assert.Equal(1, canceled);
        progress.Begin("Export", () => canceled++, hasFraction: true);
        progress.Report(.5);
        Assert.Equal(.5, bar.Value);
        progress.Complete("Complete");
        Assert.Equal(1, bar.Value);
        Assert.Equal(Visibility.Collapsed, cancel.Visibility);
        progress.Reset();
        Assert.Equal(Visibility.Collapsed, progress.Visibility);
    }

    private static void CheckFirstRunChoices()
    {
        HashSet<string>? enabled = null;
        var view = new FirstRunView(selected => enabled = selected);
        var choices = view.ChoiceList.Items.OfType<FirstRunView.Choice>().ToArray();
        view.SetupScroll.ApplyTemplate();
        var scroll = Assert.IsType<ScrollBar>(view.SetupScroll.Template.FindName("PART_VerticalScrollBar", view.SetupScroll));
        Assert.Same(view.FindResource("Label.Primary"), scroll.Foreground);
        Assert.Same(view.FindResource("Label.Tertiary"), scroll.Background);
        Assert.NotEmpty(choices);
        Assert.All(choices, choice => Assert.False(choice.Selected));
        Assert.Equal(AutomationHeadingLevel.Level1, AutomationProperties.GetHeadingLevel(view.Heading));
        Assert.Equal(view.Intro.Text, AutomationProperties.GetHelpText(view.Heading));

        Click(view.ContinueButton);
        Assert.Null(enabled);
        Assert.Equal(Visibility.Collapsed, view.ChoiceList.Visibility);
        Assert.Equal(ShellStrings.Text("FirstRunNone"), Assert.IsType<TextBlock>(Assert.Single(view.Review.Children.Cast<UIElement>())).Text);

        Click(view.BackButton);
        Assert.Equal(Visibility.Visible, view.ChoiceList.Visibility);
        choices.Single(choice => choice.Id == DynamicIslandFeature.Id).Selected = true;
        choices.Single(choice => choice.Id == CaptureFeature.Id).Selected = true;
        Click(view.ContinueButton);
        var links = view.Review.Children.OfType<Button>().ToArray();
        Assert.Equal(new[] { "Camera", "Notifications", "Microphone" }.Select(ShellStrings.Text), links.Select(link => link.Content));
        Assert.All(links, link =>
        {
            Assert.True(link.TabIndex < view.BackButton.TabIndex);
            var explanation = AutomationProperties.GetHelpText(link);
            Assert.False(string.IsNullOrWhiteSpace(explanation));
            Assert.Contains(view.Review.Children.OfType<TextBlock>(), text => text.Text == explanation);
        });
        Click(view.BackButton);
        Assert.Equal(2, choices.Count(choice => choice.Selected));
        Click(view.ContinueButton);
        Click(view.ContinueButton);
        Assert.Equal(Visibility.Visible, view.MotionExamples.Visibility);
        Assert.Null(enabled);
        Click(view.ContinueButton);
        Assert.NotNull(enabled);
        Assert.True(enabled.SetEquals([DynamicIslandFeature.Id, CaptureFeature.Id]));

        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        MotionLevel? chosenMotion = null;
        var resumed = new FirstRunView((selected, motion) => { enabled = selected; chosenMotion = motion; },
            new FirstRunDraft(1, [CaptureFeature.Id], MotionLevel.Calm, Rerun: true),
            draft => SettingsStore.Write(path, new AppSettings { SetupDraft = draft }));
        Assert.Equal(Visibility.Visible, resumed.Review.Visibility);
        resumed.LanguageMenu.SelectedIndex = 3;
        Click(resumed.ContinueButton);
        var saved = Assert.IsType<FirstRunDraft>(SettingsStore.Read(path).SetupDraft);
        Assert.Equal(2, saved.Step);
        Assert.True(saved.Rerun);
        Assert.Equal("fr", saved.Language);
        Assert.Equal(new[] { CaptureFeature.Id }, saved.Features);
        var reopened = new FirstRunView((selected, motion) => { enabled = selected; chosenMotion = motion; }, saved);
        Assert.Equal(Visibility.Visible, reopened.MotionExamples.Visibility);
        Assert.Equal(ShellStrings.Text("FirstRunFinish", System.Globalization.CultureInfo.GetCultureInfo("fr")),
            reopened.ContinueButton.Content);
        Click(reopened.ContinueButton);
        Assert.Equal(MotionLevel.Calm, chosenMotion);
        Assert.True(enabled.SetEquals([CaptureFeature.Id]));
    }

    private static void CheckSnippetEditor()
    {
        using var hooks = new InputHookService();
        using var hotkeys = new HotkeyService();
        AppSettings prefs = new() { TextSnippets = [new("first", "Existing text")] };
        using var feature = new SnippetsFeature(hooks, hotkeys, () => prefs, next => prefs = next, () => IntPtr.Zero);
        var view = Assert.IsType<StackPanel>(feature.SettingsView);
        var snippets = Assert.Single(view.Children.OfType<ComboBox>());
        var trigger = view.Children.OfType<TextBox>().Single(box =>
            AutomationProperties.GetName(box) == ShellStrings.Text("SnippetTrigger"));
        var content = view.Children.OfType<TextBox>().Single(box =>
            AutomationProperties.GetName(box) == ShellStrings.Text("SnippetBody"));
        var controls = Assert.Single(view.Children.OfType<UniformGrid>());
        var save = controls.Children.OfType<Button>().Single(button => Equals(button.Content, ShellStrings.Text("SnippetSave")));
        var remove = controls.Children.OfType<Button>().Single(button => Equals(button.Content, ShellStrings.Text("SnippetDelete")));
        Assert.Single(snippets.Items);
        Assert.Equal(ShellStrings.Text("SnippetSave"), SettingsSchema.Title(save));

        trigger.Text = "second";
        content.Text = "Added text";
        Click(save);
        Assert.Equal(2, snippets.Items.Count);
        Assert.Equal("second", Assert.IsType<TextSnippet>(snippets.SelectedItem).Trigger);

        content.Text = "Updated text";
        Click(save);
        Assert.Equal(2, snippets.Items.Count);
        Assert.Equal("Updated text", Assert.IsType<TextSnippet>(snippets.SelectedItem).Text);

        Click(remove);
        Assert.Null(snippets.SelectedItem);
        Assert.Equal("first", Assert.IsType<TextSnippet>(Assert.Single(snippets.Items.Cast<object>())).Trigger);
        Assert.Empty(trigger.Text);
    }

    private static void CheckInputSettings()
    {
        using var hooks = new InputHookService();
        using var hotkeys = new HotkeyService();
        var prefs = new AppSettings { Input = new InputPreferences { SmoothScrollDelayMilliseconds = 137 } };
        using var feature = new InputFeature(hooks, hotkeys, () => prefs, next => prefs = next, () => { });
        var view = feature.SettingsView;
        var boxes = Children(view).OfType<ComboBox>().ToArray();
        var delay = Assert.Single(boxes, picker => SettingsSchema.Title(picker) == ShellStrings.Text("InputSmoothDelay"));
        Assert.Equal("137 ms", delay.SelectedItem);
        delay.SelectedItem = "25 ms";
        Assert.Equal(25, prefs.Input.SmoothScrollDelayMilliseconds);
        var focus = Assert.Single(boxes, picker => SettingsSchema.Title(picker) == ShellStrings.Text("InputRaiseOnFocus"));
        focus.SelectedIndex = 2;
        Assert.False(prefs.Input.FocusMouseRaisesWindow);
        focus.SelectedIndex = 0;
        Assert.Null(prefs.Input.FocusMouseRaisesWindow);

        static IEnumerable<DependencyObject> Children(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var descendant in Children(child)) yield return descendant;
            }
        }
    }

    private static void CheckQuitProtectionSettings()
    {
        const string executable = @"C:\DakoFixture\retained-app.exe";
        using var hooks = new InputHookService();
        var settings = new AppSettings { ProtectedApps = new(StringComparer.OrdinalIgnoreCase) { executable } };
        using var feature = new QuitProtectionFeature(hooks, () => settings, next => settings = next);
        var panel = Assert.IsType<StackPanel>(feature.SettingsView);
        var defaultMode = Assert.Single(panel.Children.OfType<ComboBox>());
        defaultMode.SelectedIndex = (int)CloseConfirmationMode.RequireShift;
        Assert.Equal(CloseConfirmationMode.RequireShift, settings.QuitProtectionDefaultMode);
        var apps = Assert.Single(panel.Children.OfType<StackPanel>());
        var target = Assert.Single(apps.Children.OfType<ComboBox>(), picker =>
            SettingsSchema.Title(picker) == string.Format(ShellStrings.Text("QuitProtectionAppMethod"), "retained-app"));
        target.SelectedIndex = 1 + (int)CloseConfirmationMode.Hold;
        Assert.Equal(CloseConfirmationMode.Hold, settings.QuitProtectionAppModes[executable]);
        target.SelectedIndex = 0;
        Assert.False(settings.QuitProtectionAppModes.ContainsKey(executable));
        Assert.Contains(executable, settings.ProtectedApps);
    }

    private static void CheckQuitHoldRingMotion(Dako.Theme.ThemeService theme)
    {
        Assert.True(QuitProtectionFeature.BreaksHoldModifier(0x73, 0xA4, true));
        Assert.False(QuitProtectionFeature.BreaksHoldModifier(0x73, 0xA4, false));
        Assert.True(QuitProtectionFeature.BreaksHoldModifier(0x73, 0xA2, false));
        Assert.True(QuitProtectionFeature.BreaksHoldModifier(0x57, 0xA3, true));
        Assert.True(QuitProtectionFeature.BreaksHoldModifier(0x57, 0xA1, false));
        Assert.False(QuitProtectionFeature.BreaksHoldModifier(0x57, 0x41, false));
        theme.Preview(1);
        Action<TimeSpan>? advance = null;
        var clock = new Dako.Core.FrameClock(callback => advance = callback, _ => advance = null);
        using var clockScope = MotionClock.UseDeterministicClock(clock);
        try
        {
            Dako.Theme.Environment.PreviewMotion(MotionLevel.Full);
            var ring = new QuitHoldRing(null);
            ring.SetProgress(.6);
            int closed = 0;
            ring.End(completed: false, () => closed++);
            if (Dako.Theme.Environment.ContrastActive)
            {
                Assert.Equal(1, closed);
            }
            else
            {
                Assert.Equal(.6, ring.Progress);
                Assert.Equal(0, closed);
                Assert.Equal(1, clock.ClientCount);
                advance?.Invoke(TimeSpan.Zero);
                Assert.InRange(ring.Progress, 0, .6);
                advance?.Invoke(TimeSpan.FromSeconds(1));
                Assert.Equal(0, ring.Progress);
                Assert.Equal(1, closed);
            }
            Assert.Equal(0, clock.ClientCount);

            foreach (var mode in new[] { MotionLevel.Calm, MotionLevel.Off })
            {
                Dako.Theme.Environment.PreviewMotion(mode);
                var reduced = new QuitHoldRing(null);
                reduced.SetProgress(.6);
                closed = 0;
                reduced.End(completed: false, () => closed++);
                Assert.Equal(1, closed);
                Assert.Equal(0, clock.ClientCount);
            }
        }
        finally { Dako.Theme.Environment.PreviewMotion(null); theme.Preview(3); }
    }

    private static void CheckDesktopSettings(Dako.Theme.ThemeService theme)
    {
        AppSettings state = new();
        DesktopSettingsModel? model = null;
        model = new(state, next =>
        {
            state = next;
            model!.Apply(state, islandAvailable: true);
        }, _ => { });

        var view = new DesktopSettingsView(model, () => { });
        view.Measure(new Size(600, double.PositiveInfinity));
        view.Arrange(new Rect(0, 0, 600, view.DesiredSize.Height));
        FlushBindings();
        var notice = new List<string>();
        model.PropertyChanged += (_, args) => notice.Add(args.PropertyName!);
        model.Apply(state, islandAvailable: true);
        notice.Clear();

        var clock = Assert.IsType<PopUpButton>(view.FindName("ClockPicker"));
        model.SetClock(MenuBarClock.TwelveHour);
        FlushBindings();
        Assert.Equal(new[] { nameof(DesktopSettingsModel.ClockLabel) }, notice);
        Assert.Contains(ShellStrings.Text("ClockTwelveHour"), Assert.IsType<string>(clock.Label));
        var seconds = Assert.IsType<Toggle>(view.FindName("ClockSecondsToggle"));
        seconds.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
        FlushBindings();
        Assert.True(state.MenuBar.ClockSeconds);
        Assert.Equal(MenuBarClock.TwelveHour, state.MenuBar.Clock);
        model.SetAccent(true);
        FlushBindings();
        var accent = Assert.IsType<PopUpButton>(view.FindName("AccentPicker"));
        Assert.Contains(ShellStrings.Text("AccentBlue"), Assert.IsType<string>(accent.Label));

        foreach (var width in new[] { 420d, 540d, 720d })
        {
            view.Measure(new Size(width, double.PositiveInfinity));
            view.Arrange(new Rect(0, 0, width, view.DesiredSize.Height));
            Assert.True(view.DesiredSize.Width <= width);
        }
        theme.Preview(2);
        Assert.Same(view.FindResource("Label.Primary"), view.FindResource("ShellForeground"));
        Assert.IsType<SolidColorBrush>(view.FindResource("Island.StatePressed"));
    }

    private static void FlushBindings() => Dispatcher.CurrentDispatcher.Invoke(
        static () => { }, DispatcherPriority.ApplicationIdle);

    private static void CheckIslandPages()
    {
        var feed = new FixtureFeed();
        Assert.Equal(0, feed.ReadCount);
        feed.Activate();
        feed.Activate();
        Assert.Equal(1, feed.ReadCount);
        var rows = Assert.IsType<ItemsControl>(feed.View.FindName("Rows"));
        Assert.Single(rows.Items);
        feed.Deactivate();
        feed.Deactivate();
        Assert.Equal(1, feed.StopCount);
        feed.Activate();
        Assert.Equal(2, feed.ReadCount);
        feed.Deactivate();

        var camera = new IslandCameraPage(() => new(), _ => { });
        var capture = Assert.IsType<Button>(camera.FindName("CaptureToggle"));
        var preview = Assert.IsType<Image>(camera.FindName("Preview"));
        Assert.False(capture.IsEnabled);
        Assert.Equal(Visibility.Collapsed, preview.Visibility);

        var music = new IslandMusicPage();
        var lyrics = Assert.IsType<Button>(music.FindName("Lyrics"));
        music.Measure(new Size(258, double.PositiveInfinity));
        music.Arrange(new Rect(0, 0, 258, music.DesiredSize.Height));
        FlushBindings();
        var withoutLyrics = music.DesiredSize;
        lyrics.Visibility = Visibility.Visible;
        music.InvalidateMeasure();
        FlushBindings();
        music.Measure(new Size(258, double.PositiveInfinity));
        Assert.True(music.DesiredSize.Height > withoutLyrics.Height,
            $"Music layout with Lyrics measured {music.DesiredSize.Height} DIPs; before it measured {withoutLyrics.Height} DIPs.");
        Assert.True(music.DesiredSize.Width <= 258);
    }

    private static void CheckTimerAndDownloads()
    {
        AppSettings settings = new();
        var clock = new IslandTimer();
        var timer = new IslandTimerPage(clock, () => settings, next => settings = next, () => { });
        timer.Ruler.Value = 7;
        Assert.Equal(7, settings.IslandTimerMinutes);
        Click(timer.PomodoroModeTab);
        Assert.Equal(Visibility.Visible, timer.Options.Visibility);
        Click(timer.StartReset);
        Assert.Equal(TimerMode.Pomodoro, clock.Mode);
        Assert.True(clock.Running);
        Assert.Equal(Visibility.Collapsed, timer.Options.Visibility);
        Click(timer.RunPause);
        Assert.False(clock.Running);
        Click(timer.StartReset);
        Assert.False(clock.Active);

        int chose = 0;
        int cleared = 0;
        (DownloadAction Action, string File, int Generation)? invocation = null;
        var downloads = new IslandDownloadsPage(() => chose++, () => cleared++, () => { },
            (action, name, generation) => invocation = (action, name, generation));
        downloads.Render(string.Empty, 1, false, [], allowShelf: true);
        Assert.Equal(Visibility.Visible, downloads.Choose.Visibility);
        Click(downloads.Choose);
        Assert.Equal(1, chose);
        downloads.Render("fixture", 2, true, [], allowShelf: true);
        Click(downloads.Clear);
        Assert.Equal(1, cleared);

        var pending = new IslandDownload("archive.zip.part", true, DateTime.UtcNow) { ReceivedBytes = 100 };
        downloads.Render("fixture", 3, false, [pending], allowShelf: true);
        var row = Assert.IsType<IslandDownloadCard>(downloads.Rows.Children[0]);
        Assert.Equal(Visibility.Visible, row.Progress.Visibility);
        downloads.Render("fixture", 3, false, [pending with { ReceivedBytes = 200 }], allowShelf: true);
        Assert.Same(row, downloads.Rows.Children[0]);
        Assert.Equal(IslandDownloads.FormatBytes(200), row.SizeText.Text);
        downloads.Render("fixture", 3, false, [pending with { InProgress = false, Active = false }], allowShelf: true);
        Assert.Same(row, downloads.Rows.Children[0]);
        Assert.Equal(Visibility.Visible, row.Open.Visibility);
        Click(row.Reveal);
        Assert.Equal((DownloadAction.Reveal, pending.Name, 3), invocation);

        var controls = new IslandControlsPage(null, null, null, showEmpty: true);
        Assert.Equal(Visibility.Visible, controls.EmptyState.Visibility);
        Assert.Equal(Visibility.Collapsed, controls.ShortcutSlot.Visibility);
        var expanded = new IslandExpandedView();
        expanded.Page.Content = controls;
        Assert.Same(controls, expanded.Page.Content);
    }

    private static async Task CheckCalendarPageAsync()
    {
        using var temp = new TemporaryDirectory();
        var file = Path.Combine(temp.Path, "page.ics");
        var start = DateTime.Now.AddHours(2);
        string IcalTime(DateTime value) => value.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'",
            System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(file, string.Join("\r\n", new[]
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "BEGIN:VEVENT", "UID:headless-calendar",
            "DTSTAMP:" + IcalTime(DateTime.Now), "DTSTART:" + IcalTime(start), "DTEND:" + IcalTime(start.AddHours(1)),
            "SUMMARY:Review documents", "END:VEVENT", "END:VCALENDAR", ""
        }));
        AppSettings preferences = new() { IslandCalendarFile = file };
        var calendar = new IslandCalendarPage(file, () => preferences, () => { }, () => { }, _ => { }, _ => { }, () => { },
            (_, _) => { }, _ => { });
        calendar.UpdatePosition(start.Date, start.Date, false, 250);
        calendar.Activate();
        await calendar.RefreshAsync();

        var group = Assert.IsType<StackPanel>(Assert.Single(calendar.Entries.Children.Cast<UIElement>()));
        var appointment = Assert.IsType<IslandCalendarCard>(Assert.Single(group.Children.Cast<UIElement>()));
        Assert.Equal("Review documents", Assert.IsType<IslandAppointment>(appointment.Tag).Title);
        calendar.UpdatePosition(start.Date, start.Date, false, 250);
        Assert.Same(group, Assert.Single(calendar.Entries.Children.Cast<UIElement>()));

        var before = IslandCalendar.Stamp(file);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = CalendarStore.Watch(file, calendar.Dispatcher, () => changed.TrySetResult());
        Assert.NotNull(watch);
        var replacement = Path.Combine(temp.Path, "replacement.ics");
        File.WriteAllText(replacement, File.ReadAllText(file).Replace("Review documents", "Review schedules", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(replacement, before.LastWrite);
        File.Move(replacement, file, overwrite: true);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var after = IslandCalendar.Stamp(file);
        Assert.Equal(before.LastWrite, after.LastWrite);
        Assert.Equal(before.Length, after.Length);
        Assert.True(after.Version > before.Version);
        await calendar.RefreshAsync();
        group = Assert.IsType<StackPanel>(Assert.Single(calendar.Entries.Children.Cast<UIElement>()));
        appointment = Assert.IsType<IslandCalendarCard>(Assert.Single(group.Children.Cast<UIElement>()));
        Assert.Equal("Review schedules", Assert.IsType<IslandAppointment>(appointment.Tag).Title);

        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        File.Move(file, replacement);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(-1, IslandCalendar.Stamp(file).Length);
        await calendar.RefreshAsync();

        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        File.Move(replacement, file);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await calendar.RefreshAsync();
        group = Assert.IsType<StackPanel>(Assert.Single(calendar.Entries.Children.Cast<UIElement>()));
        appointment = Assert.IsType<IslandCalendarCard>(Assert.Single(group.Children.Cast<UIElement>()));
        Assert.Equal("Review schedules", Assert.IsType<IslandAppointment>(appointment.Tag).Title);

        calendar.UpdatePosition(start.Date, start.Date, true, 250);
        Assert.Equal(Visibility.Visible, calendar.MonthView.Visibility);
        Assert.Equal(Visibility.Collapsed, calendar.WeekView.Visibility);
        calendar.Deactivate();
        Assert.True(calendar.RefreshAsync().IsCompletedSuccessfully);
    }

    private static void CheckKeepAwakeDeadline()
    {
        using var hotkeys = new HotkeyService();
        AppSettings preferences = new();
        var requests = new List<PowerRequestFixture>();
        var deadlines = new List<PowerDeadlineFixture>();
        var states = new List<(bool Active, TimeSpan? Remaining)>();
        long elapsed = 100;
        using var awake = new KeepAwakeFeature(hotkeys, () => preferences, next => preferences = next,
            _ =>
            {
                var request = new PowerRequestFixture();
                requests.Add(request);
                return request;
            }, () => elapsed, (delay, callback) =>
            {
                var deadline = new PowerDeadlineFixture(delay, callback);
                deadlines.Add(deadline);
                return deadline;
            });
        awake.StateChanged += () => states.Add((awake.IsActive, awake.Remaining));

        awake.SetPanelDuration(0);
        Assert.Equal((true, (TimeSpan?)null), Assert.Single(states));
        Assert.Empty(deadlines);

        awake.SetPanelDuration(1);
        var deadline = Assert.Single(deadlines);
        Assert.Equal(TimeSpan.FromMinutes(1), deadline.Delay);
        Assert.Equal((true, (TimeSpan?)TimeSpan.FromMinutes(1)), states[1]);
        Assert.Equal(1, preferences.KeepAwakeLastMinutes);
        Assert.Single(requests);

        elapsed += 60_000;
        deadline.Invoke();
        Assert.True(deadline.Disposed);
        Assert.True(requests[0].Disposed);
        Assert.Equal((false, (TimeSpan?)null), states[2]);
        Assert.Single(deadlines);

        awake.SetPanelDuration(2);
        awake.SetPanelDuration(0);
        Assert.Equal(TimeSpan.FromMinutes(2), deadlines[1].Delay);
        Assert.True(deadlines[1].Disposed);
        Assert.Equal((true, (TimeSpan?)null), states[^1]);
        Assert.False(requests[1].Disposed);
        awake.Dispose();
        Assert.True(requests[1].Disposed);
        Assert.Equal((false, (TimeSpan?)null), states[^1]);
    }

    private class PowerRequestFixture : IDisposable
    {
        internal bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class PowerDeadlineFixture(TimeSpan delay, Action callback) : PowerRequestFixture
    {
        internal TimeSpan Delay { get; } = delay;
        internal void Invoke() => callback();
    }

    private static async Task CheckBrightnessDebounceAsync()
    {
        var firstWrite = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finalWrite = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseFirstWrite = new ManualResetEventSlim();
        int writes = 0;
        using var view = new BrightnessView("fixture", _ => { }, () => [new BrightnessTarget("fixture", "Fixture", 40)], (_, value) =>
        {
            if (Interlocked.Increment(ref writes) == 1)
            {
                firstWrite.TrySetResult(value);
                releaseFirstWrite.Wait(TimeSpan.FromSeconds(5));
            }
            else
                finalWrite.TrySetResult(value);
        });
        await view.Refresh();
        var slider = Assert.IsType<ModuleSlider>(view.Panel.Children[0]);
        Assert.True(slider.IsEnabled);
        Assert.Equal(40, slider.Value);
        slider.Value = 51;
        try
        {
            Assert.Equal(51, await firstWrite.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            slider.Value = 66;
            slider.Value = 73;
        }
        finally { releaseFirstWrite.Set(); }
        Assert.Equal(73, await finalWrite.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        slider.Value = 89;
        view.Pause();
        await Task.Delay(250);
        Assert.Equal(2, Volatile.Read(ref writes));
    }

    private static void CheckTrayCardAccessibility()
    {
        using var input = new InputHookService();
        var body = Assert.IsType<StackPanel>(TrayPanelView.OrderedCards(
        [
            new("audio", "Audio", Icon.Sound, () => new StackPanel()),
            new("display", "Display", Icon.Display, () => new StackPanel()),
            new("unavailable", "Unavailable", Icon.Settings, null)
        ], "missing,display,display,unavailable", input, _ => { }));
        var reorder = Assert.IsType<PopUpButton>(body.Children[0]);
        Assert.Equal(ShellStrings.Text("TrayReorderCards"), AutomationProperties.GetName(reorder));
        Assert.Equal(3, body.Children.Count);

        var card = Assert.IsType<Card>(body.Children[1]);
        var section = Assert.IsType<StackPanel>(card.Child);
        var header = Assert.IsAssignableFrom<Button>(section.Children[0]);
        var content = Assert.IsType<Border>(section.Children[1]);
        var peer = Assert.IsAssignableFrom<AutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(header));
        Assert.Equal("Display", peer.GetName());
        Assert.Equal(32, header.MinHeight);
        var expansion = Assert.IsAssignableFrom<IExpandCollapseProvider>(peer.GetPattern(PatternInterface.ExpandCollapse));
        Assert.Equal(ExpandCollapseState.Expanded, expansion.ExpandCollapseState);
        expansion.Collapse();
        Assert.Equal(ExpandCollapseState.Collapsed, expansion.ExpandCollapseState);
        Assert.Equal(Visibility.Collapsed, content.Visibility);
        expansion.Expand();
        Assert.Equal(Visibility.Visible, content.Visibility);

        var audio = Assert.IsType<Card>(body.Children[2]);
        var audioSection = Assert.IsType<StackPanel>(audio.Child);
        Assert.Equal("Audio", AutomationProperties.GetName(audioSection.Children[0]));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void CheckIslandShape()
    {
        var notch = IslandShape.Outline(166, 32, attached: true, margin: 3);
        var capsule = IslandShape.Outline(166, 32, attached: false, margin: 3);
        Assert.True(notch.IsFrozen && capsule.IsFrozen);
        Assert.True(notch.FillContains(new Point(83, 1)));
        Assert.False(capsule.FillContains(new Point(83, 1)));
        Assert.True(capsule.FillContains(new Point(83, 16)));
        Assert.False(notch.FillContains(new Point(1, 31)));
    }

    private static void CheckIslandWindowPlacement()
    {
        var area = new System.Drawing.Rectangle(32, 48, 1000, 600);
        var secondary = new System.Drawing.Rectangle(-1920, -120, 1920, 1080);
        foreach (uint dpi in new uint[] { 96, 120, 144, 192 })
        {
            var narrow = IslandWindow.PixelBounds(secondary, new Size(166, 32), dpi);
            var wide = IslandWindow.PixelBounds(secondary, new Size(623, 291), dpi);
            Assert.Equal(secondary.Top, narrow.Top);
            Assert.Equal(secondary.Top, wide.Top);
            Assert.Equal(-960, narrow.Left + (narrow.Width + 1) / 2);
            Assert.Equal(-960, wide.Left + (wide.Width + 1) / 2);
        }

        var window = OverlayHost.Create("Placement fixture", false, 166, 32, layered: true);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var hwnd = new HWND(handle);
            var source = HwndSource.FromHwnd(handle);
            var island = new IslandWindow(window);
            island.PlaceAt(area);
            int changes = 0;
            source.AddHook(CountChanges);
            island.Fit(new Size(480, 245), railsVisible: true);
            Assert.Equal(1, changes);
            Assert.True(PInvoke.GetWindowRect(hwnd, out var rect));
            var expected = IslandWindow.PixelBounds(area, new Size(588, 245), PInvoke.GetDpiForWindow(hwnd));
            Assert.Equal(expected, System.Drawing.Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom));
            island.Fit(new Size(480, 245), railsVisible: true);
            island.PlaceAt(area);
            Assert.Equal(1, changes);

            IntPtr CountChanges(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                if (message == 0x0047) changes++;
                return IntPtr.Zero;
            }
        }
        finally { window.Close(); }
    }

    private static void CheckIslandAgentWidth()
    {
        var now = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        var turn = new IslandAgentTurn(now, now);
        var compact = new IslandCompactAgent(166, 32, (_, _) => 10, () => { });
        var width = compact.Update(turn, now.AddSeconds(60));
        for (int seconds = 61; seconds < 120; seconds++)
            Assert.Equal(width, compact.Update(turn, now.AddSeconds(seconds)));
        Assert.True(compact.Update(turn, now.AddHours(1)) >= width);
    }

    private static void CheckConstrainedTopBarLayout()
    {
        static Button Item(double width) => new() { Width = width, Height = 28 };
        var system = Item(40);
        var overflow = Item(32);
        var app = Item(120);
        var edit = Item(90);
        var view = Item(95);
        var file = Item(85);
        var appRow = new TopBarControlRow([system, app, edit, view, file, overflow],
            [system, overflow, app, edit, view, file], alignRight: false, flexible: app, minimumFlexibleWidth: 65);

        var battery = Item(30);
        var network = Item(28);
        var fullClock = Item(174);
        var compactClock = Item(65);
        var statusRow = new TopBarControlRow([battery, network, fullClock, compactClock],
            [battery, network, fullClock, compactClock], alignRight: true, alternatives: (fullClock, compactClock));

        foreach (var scale in new[] { 1d, 1.25, 1.5, 2d, 1d })
        {
            Arrange(appRow, 480 / scale);
            Arrange(statusRow, 260 / scale);
            Assert.Equal(Visibility.Visible, overflow.Visibility);
            Assert.Equal(Visibility.Visible, system.Visibility);
            Assert.Equal(scale == 1d ? Visibility.Visible : Visibility.Hidden, fullClock.Visibility);
            Assert.Equal(scale == 1d ? Visibility.Hidden : Visibility.Visible, compactClock.Visibility);
            AssertInside(appRow);
            AssertInside(statusRow);
        }

        static void Arrange(TopBarControlRow row, double width)
        {
            row.Measure(new Size(width, 28));
            row.Arrange(new Rect(0, 0, width, 28));
        }

        static void AssertInside(TopBarControlRow row)
        {
            var visible = row.Children.OfType<FrameworkElement>().Where(child => child.Visibility == Visibility.Visible).ToArray();
            var slots = visible.Select(LayoutInformation.GetLayoutSlot).OrderBy(slot => slot.Left).ToArray();
            double right = 0;
            foreach (var slot in slots)
            {
                Assert.True(slot.Left >= right - .01);
                Assert.True(slot.Right <= row.ActualWidth + .01);
                right = slot.Right;
            }
        }
    }

    private void MeasureHeadlessLayouts()
    {
        const int itemCount = 30;
        var actions = Enumerable.Range(1, itemCount).Select(index => index switch
        {
            1 => new QuickAction("App · Fixture", () => { }, Category: QuickCategory.Apps),
            2 => new QuickAction("30 × 20 = 600", () => { }, Category: QuickCategory.Calculations),
            _ => new QuickAction($"File · Fixture {index}", () => { }, Category: QuickCategory.Files)
        }).ToArray();

        void ArrangeCommandBar()
        {
            var view = new CommandBarView(compact: false);
            var groups = new ListCollectionView(actions);
            groups.GroupDescriptions.Add(new PropertyGroupDescription(nameof(QuickAction.Kind)));
            view.Results.ItemsSource = groups;
            view.ShowCount(actions.Length);
            MeasureAndArrange(view, 560, 505);
            Assert.Equal(itemCount, view.Results.Items.Count);
        }

        void ArrangeSwitcher()
        {
            var view = new SwitcherGallery();
            for (int index = 0; index < itemCount; index++)
                view.Items.Add(new SwitcherTile(new DesktopWindow(IntPtr.Zero, 0, $"Fixture {index + 1}"),
                    null, null, simple: false, _ => { }));
            MeasureAndArrange(view, 900, 560);
            Assert.Equal(itemCount, view.Items.Count);
        }

        output.WriteLine($"Layout with 30 synthetic command results, median of seven after warmup: {MedianMs(ArrangeCommandBar):F2} ms");
        output.WriteLine($"Layout with 30 synthetic switcher tiles, median of seven after warmup: {MedianMs(ArrangeSwitcher):F2} ms");

        static double MedianMs(Action measure)
        {
            measure();
            var samples = new double[7];
            for (int index = 0; index < samples.Length; index++)
            {
                long start = Stopwatch.GetTimestamp();
                measure();
                samples[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(samples);
            return samples[samples.Length / 2];
        }

        static void MeasureAndArrange(FrameworkElement view, double width, double height)
        {
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
        }
    }

    private async Task MeasureClipboardPersistenceAsync()
    {
        using var temp = new TemporaryDirectory();
        var images = Enumerable.Range(0, 3).Select(seed =>
        {
            const int side = 512;
            var pixels = new byte[side * side * 4];
            new Random(seed + 42).NextBytes(pixels);
            var raster = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgr32, null, pixels, side * 4);
            using var encoded = new MemoryStream();
            ScreenCapture.WritePng(raster, encoded);
            return encoded.ToArray();
        }).ToArray();
        var errors = new List<Exception>();
        var legacy = Path.Combine(temp.Path, "fixture.bin");
        var (textMs, imageMs) = await Task.Run(() =>
        {
            var store = new HistoryStore(legacy, errors.Add);
            var items = new List<ClipboardItem>();
            var text = new List<double>();
            var image = new List<double>();
            for (int index = 0; index < 20; index++)
            {
                bool isImage = index >= 17;
                byte[]? data = isImage ? images[index - 17] : null;
                var item = new ClipboardItem(Guid.NewGuid(), isImage ? ClipKind.Image : ClipKind.Text,
                    isImage ? null : $"Generated clip {index:D2}", null, data, DateTimeOffset.UtcNow).WithHash();
                items.Insert(0, item);
                long start = Stopwatch.GetTimestamp();
                store.Save(items);
                (isImage ? image : text).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            var nextLaunch = new HistoryStore(legacy, errors.Add);
            var loaded = nextLaunch.Load();
            Assert.Equal(20, loaded.Count);
            Assert.Equal(3, loaded.Count(item => item.Kind == ClipKind.Image));
            Assert.Null(loaded[0].Image);
            Assert.NotNull(loaded[0].Thumbnail);
            Assert.Equal(images[^1], nextLaunch.ResolveImage(loaded[0]).Image);
            Assert.Empty(errors);
            return (Median(text), Median(image));
        });
        output.WriteLine($"Encrypted clipboard persistence, median of 17 generated text writes: {textMs:F2} ms");
        output.WriteLine($"Encrypted clipboard persistence, median of three generated 512×512 PNG writes: {imageMs:F2} ms");

        static double Median(List<double> samples)
        {
            samples.Sort();
            return samples[samples.Count / 2];
        }
    }

    private sealed class FixtureFeed : IslandFeedPage
    {
        internal int ReadCount;
        internal int StopCount;
        protected override IslandFeedContent Error => new("IslandAgentsError", []);
        protected override void OnDeactivated() => StopCount++;

        protected override Task<IslandFeedContent> ReadAsync(bool requestAccess)
        {
            ReadCount++;
            return Task.FromResult(new IslandFeedContent("IslandAgentsChecking", [new("Agent")]));
        }
    }

    [Theory]
    [InlineData("en", "Window", "Battery")]
    [InlineData("de", "Fenster", "Akku")]
    [InlineData("fr", "Fenêtre", "Batterie")]
    [InlineData("es", "Ventana", "Batería")]
    public void TopBarUsesLocalizedLabelsAndStatusFormats(string cultureName, string window, string battery)
    {
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
            Assert.Equal(window, ShellStrings.Text("TopBarWindow"));
            Assert.Contains(battery, string.Format(ShellStrings.Text("TopBarBatteryCharge"), "50%"));
            Assert.Contains("50%", string.Format(ShellStrings.Text("TopBarCharging"), "50%"));
            Assert.DoesNotContain("TopBar", ShellStrings.Text("TopBarNetworkUnavailable"));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    [Theory]
    [InlineData("en", "Search windows", "No matching clipboard entries.", "Calculation", "Reorder cards")]
    [InlineData("de", "Fenster suchen", "Keine passenden Einträge gefunden.", "Berechnung", "Karten neu anordnen")]
    [InlineData("fr", "Rechercher des fenêtres", "Aucun élément correspondant.", "Calcul", "Réorganiser les cartes")]
    [InlineData("es", "Buscar ventanas", "No hay elementos que coincidan.", "Cálculo", "Reordenar tarjetas")]
    public void UtilityLabelsAndCommandKindsUseTheSelectedCulture(string culture, string switcher, string clipboard,
        string kind, string reorder)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
            Assert.Equal(switcher, ShellStrings.Text("SwitcherSearch"));
            Assert.Equal(clipboard, ShellStrings.Text("ClipboardEmpty"));
            Assert.Equal(reorder, ShellStrings.Text("TrayReorderCards"));
            var result = new QuickAction("30 × 20 = 600", () => { }, Category: QuickCategory.Calculations);
            Assert.Equal(kind, result.Kind);
            Assert.Equal(QuickCategory.Calculations, result.Category);
            Assert.True(QuickToolsFeature.Matches(result, QuickCategory.All, kind));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public async Task PackagedIndexRefreshesAfterChangeDuringAnInFlightRead()
    {
        Action? invalidate = null;
        int enumerations = 0;
        int disposals = 0;
        using var finishFirst = new ManualResetEventSlim();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var index = new PackagedCommandIndex(() =>
        {
            int count = Interlocked.Increment(ref enumerations);
            if (count == 1)
            {
                started.SetResult();
                if (!finishFirst.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Package index fixture was not released.");
            }
            return [new QuickAction(count == 1 ? "removed app" : "current app", () => { })];
        }, callback =>
        {
            invalidate = callback;
            return new TestAction(() => disposals++);
        });

        var first = index.ReadAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        invalidate!();
        var second = index.ReadAsync();
        Assert.Equal(1, Volatile.Read(ref enumerations));
        finishFirst.Set();
        Assert.Equal("current app", Assert.Single(await first.WaitAsync(TimeSpan.FromSeconds(5))).Label);
        Assert.Equal("current app", Assert.Single(await second.WaitAsync(TimeSpan.FromSeconds(5))).Label);
        Assert.Equal("current app", Assert.Single(await index.ReadAsync()).Label);
        Assert.Equal(2, enumerations);
        index.Dispose();
        invalidate();
        Assert.Empty(await index.ReadAsync());
        Assert.Equal(1, disposals);
    }

    private sealed class TestAction(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    [Fact]
    public void WinEventAdapterRoutesCloakAndUncloakInTheRightDirection()
    {
        Assert.Equal(WindowChange.Cloak, WindowCatalog.ObjectChange(0x8017));
        Assert.Equal(WindowChange.Uncloak, WindowCatalog.ObjectChange(0x8018));
        Assert.Null(WindowCatalog.ObjectChange(0x800B));
    }

    [Fact]
    public void HookLifecycleInstallsOnlyNeededDevicesAndFiltersMouseMovement()
    {
        var active = new Dictionary<int, InputHookService.Hook>();
        var installed = new List<int>();
        var removed = new List<int>();
        int forwarded = 0;
        int clicks = 0;
        using var service = new InputHookService((kind, callback) =>
        {
            installed.Add(kind);
            active.Add(kind, callback);
            return new IntPtr(kind);
        }, handle =>
        {
            removed.Add(handle.ToInt32());
            active.Remove(handle.ToInt32());
        }, (_, _, _) =>
        {
            forwarded++;
            return IntPtr.Zero;
        });

        using var empty = service.Subscribe(null);
        Assert.Empty(installed);
        var keyboard = service.Subscribe(_ => false);
        Assert.Equal(new[] { 13 }, installed);
        var click = service.Subscribe(null, _ => { clicks++; return true; }, mouseMoves: false);
        Assert.Equal(new[] { 13, 14 }, installed);

        var data = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.WriteInt32(data, 8, 0);
            Marshal.WriteInt32(data, 12, 0);
            service.OnHookThread(() =>
            {
                Assert.Equal(IntPtr.Zero, active[14](0, new IntPtr(0x0200), data));
                Assert.Equal(new IntPtr(1), active[14](0, new IntPtr(0x0201), data));
            });
        }
        finally { Marshal.FreeHGlobal(data); }

        Assert.Equal(1, clicks);
        Assert.Equal(1, forwarded);
        click.Dispose();
        Assert.Equal(new[] { 14 }, removed);
        Assert.Contains(13, active.Keys);
        keyboard.Dispose();
        Assert.Equal(new[] { 14, 13 }, removed);
        Assert.Empty(active);
    }

    [Fact]
    public void ProcessCatalogResolvesTheCurrentExecutableConsistently()
    {
        uint process = (uint)Environment.ProcessId;
        var first = WindowAppInfo.Executable(process);
        Assert.NotNull(first);
        Assert.Equal(first, WindowAppInfo.Executable(process));
        Assert.True(File.Exists(first));
    }

    [Fact]
    public void ProcessCatalogReadsEachProcessIdentityOnce()
    {
        var cache = new ProcessCatalog();
        int reads = 0;
        string? Read(string? path) { reads++; return path; }
        Assert.Equal("old.exe", cache.GetOrRead(10, 100, _ => Read("old.exe")));
        Assert.Equal("old.exe", cache.GetOrRead(10, 100, _ => Read("unexpected")));
        Assert.Equal("new.exe", cache.GetOrRead(10, 200, _ => Read("new.exe")));
        Assert.Null(cache.GetOrRead(11, 200, _ => Read(null)));
        Assert.Null(cache.GetOrRead(11, 200, _ => Read("unexpected")));
        Assert.Equal(3, reads);
    }

    [Fact]
    public void MonitorTracePreservesGapsAndIsolatedSamples()
    {
        var line = new System.Windows.Media.StreamGeometry();
        var fill = new System.Windows.Media.StreamGeometry();
        GraphTrace.Write([20, null, 40, 60], 100, new Rect(0, 2, 30, 34), 38, line, fill, markIsolated: true);

        var pen = new System.Windows.Media.Pen(System.Windows.Media.Brushes.Black, 1);
        Assert.True(line.StrokeContains(pen, new Point(.5, 29.2)));
        Assert.True(line.StrokeContains(pen, new Point(25, 19)));
        Assert.False(line.StrokeContains(pen, new Point(10, 27)));
        Assert.True(fill.FillContains(new Point(25, 30)));
        Assert.False(fill.FillContains(new Point(10, 30)));
    }

    [Fact]
    public void MetricsOnlyScheduleRequestedReadingsAndUseIndividualRates()
    {
        var hub = new MetricsHub();
        Assert.Null(hub.Next);
        hub.SetDemand(MetricDemand.Cpu | MetricDemand.Battery, 1000);
        Assert.Equal(MetricDemand.Cpu | MetricDemand.Battery, hub.TakeDue(1000));
        Assert.Equal(3000, hub.Next);
        Assert.Equal(MetricDemand.Cpu, hub.TakeDue(3000));
        hub.SetDemand(MetricDemand.Battery, 4500);
        Assert.Equal(11000, hub.Next);
        hub.SetDemand(MetricDemand.None, 4600);
        Assert.Null(hub.Next);
    }

    [Fact]
    public void AgentTailContinuesFromTheLastCompleteRecord()
    {
        using var temp = new TemporaryDirectory();
        var now = DateTime.Now;
        var directory = Directory.CreateDirectory(Path.Combine(temp.Path, "sessions", now.ToString("yyyy/MM/dd",
            System.Globalization.CultureInfo.InvariantCulture)));
        var log = Path.Combine(directory.FullName, "rollout-test.jsonl");
        var timestamp = now.AddSeconds(-1).ToUniversalTime().ToString("O");
        string Entry(string type) => JsonSerializer.Serialize(new
        {
            timestamp, type = "event_msg", payload = new { type, turn_id = "fixture" }
        });
        File.WriteAllText(log, Entry("task_started") + Environment.NewLine + Entry("task_complete"));
        File.SetLastWriteTimeUtc(log, now.AddSeconds(-1).ToUniversalTime());
        Assert.Single(IslandAgents.LiveCodexTurns(temp.Path, now));
        File.AppendAllText(log, Environment.NewLine);
        File.SetLastWriteTimeUtc(log, now.ToUniversalTime());
        Assert.Empty(IslandAgents.LiveCodexTurns(temp.Path, now.AddSeconds(1)));
    }

    [Fact]
    public void ContentMigrationPreservesPreferencesAndAllThreeLibraries()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        var old = new AppSettings
        {
            IslandCompact = true,
            ScratchNotes = [new(Guid.NewGuid(), "Note", "Body")],
            ShelfItems = [new(Guid.NewGuid(), "On the shelf", null)],
            TextSnippets = [new("test", "Expanded")]
        };
        SettingsStore.Write(path, old);
        var store = new SettingsStore(path, string.Empty);
        store.Persist(store.Load());
        Assert.DoesNotContain(nameof(AppSettings.ScratchNotes), File.ReadAllText(path));
        var loaded = new SettingsStore(path, string.Empty).Load();
        Assert.True(loaded.IslandCompact);
        Assert.Equal(old.ScratchNotes, loaded.ScratchNotes);
        Assert.Equal(old.ShelfItems, loaded.ShelfItems);
        Assert.Equal(old.TextSnippets, loaded.TextSnippets);
        var contentPath = Path.ChangeExtension(path, ".content.json");
        var originalContent = File.ReadAllBytes(contentPath);
        Assert.Equal(originalContent, File.ReadAllBytes(contentPath + ".bak"));
        File.Delete(contentPath + ".bak");
        store.Persist(loaded with { IslandCompact = false });
        Assert.Equal(originalContent, File.ReadAllBytes(contentPath + ".bak"));
        store.Persist(loaded with { ScratchNotes = [] });
        Assert.Equal(originalContent, File.ReadAllBytes(contentPath + ".bak"));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("""{"Version":1,"TextSnippets":[null]}""")]
    public void SavingPreferencesAfterContentLoadFailsPreservesContentAndBackup(string damaged)
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        var contentPath = Path.ChangeExtension(path, ".content.json");
        var initial = new SettingsStore(path, string.Empty);
        initial.Persist(initial.Load() with { ScratchNotes = [new(Guid.NewGuid(), "Note", "Body")] });
        var backup = File.ReadAllBytes(contentPath + ".bak");
        File.WriteAllText(contentPath, damaged);

        var store = new SettingsStore(path, string.Empty);
        var settings = store.Load();
        Assert.NotNull(store.ContentLoadError);
        store.Persist(settings with { IslandCompact = true });
        Assert.True(SettingsStore.Read(path).IslandCompact);
        Assert.Throws<InvalidOperationException>(() => store.Persist(settings with
        {
            ScratchNotes = [new(Guid.NewGuid(), "New note", "New body")]
        }));
        Assert.Equal(damaged, File.ReadAllText(contentPath));
        Assert.Equal(backup, File.ReadAllBytes(contentPath + ".bak"));
    }

    [Fact]
    public void ContentBackupRestoreValidatesAndPreservesTheBackup()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        var contentPath = Path.ChangeExtension(path, ".content.json");
        var backupPath = contentPath + ".bak";
        var note = new ScratchNote(Guid.NewGuid(), "Saved", "Original");
        var store = new SettingsStore(path, string.Empty);
        store.Persist(store.Load() with { ScratchNotes = [note] });
        var good = File.ReadAllBytes(backupPath);
        File.Delete(contentPath);
        File.WriteAllText(backupPath, """{"Version":1,"TextSnippets":[null]}""");
        store.Load();
        Assert.True(store.CanRestoreContentBackup);
        Assert.Throws<InvalidDataException>(() => store.RestoreContentBackup());
        Assert.False(File.Exists(contentPath));

        File.WriteAllBytes(backupPath, good);
        Assert.Equal(note, Assert.Single(store.RestoreContentBackup().ScratchNotes));
        Assert.Null(store.ContentLoadError);
        Assert.Equal(good, File.ReadAllBytes(contentPath));
        Assert.Equal(good, File.ReadAllBytes(backupPath));
        Assert.Throws<InvalidOperationException>(() => store.RestoreContentBackup());
    }

    [Fact]
    public void MissingContentWithABackupBlocksContentWrites()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        var contentPath = Path.ChangeExtension(path, ".content.json");
        var backupPath = contentPath + ".bak";
        var initial = new SettingsStore(path, string.Empty);
        var blank = initial.Load();
        Assert.Null(initial.ContentLoadError);
        initial.Persist(blank with { ScratchNotes = [new(Guid.NewGuid(), "Saved", "Original")] });
        var backup = File.ReadAllBytes(backupPath);
        File.Delete(contentPath);

        var store = new SettingsStore(path, string.Empty);
        var fallback = store.Load();
        Assert.NotNull(store.ContentLoadError);
        store.Persist(fallback with { IslandCompact = true });
        Assert.True(SettingsStore.Read(path).IslandCompact);
        Assert.False(File.Exists(contentPath));
        Assert.Equal(backup, File.ReadAllBytes(backupPath));
        Assert.Throws<InvalidOperationException>(() => store.Persist(fallback with
        {
            IslandCompact = true,
            TextSnippets = [new("sample", "New snippet")]
        }));
        Assert.False(File.Exists(contentPath));
        Assert.Equal(backup, File.ReadAllBytes(backupPath));
    }

    [Fact]
    public void SavingAfterLockedContentOrDamagedPreferencesPreservesTheLibraries()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        var contentPath = Path.ChangeExtension(path, ".content.json");
        var initial = new SettingsStore(path, string.Empty);
        initial.Persist(initial.Load() with { ScratchNotes = [new(Guid.NewGuid(), "Note", "Body")] });
        var original = File.ReadAllBytes(contentPath);

        var lockedStore = new SettingsStore(path, string.Empty);
        using (File.Open(contentPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var fallback = lockedStore.Load();
            Assert.NotNull(lockedStore.ContentLoadError);
            lockedStore.Persist(fallback with { IslandCompact = true });
        }
        Assert.Equal(original, File.ReadAllBytes(contentPath));

        File.WriteAllText(path, "{broken");
        var damagedStore = new SettingsStore(path, string.Empty);
        Assert.ThrowsAny<JsonException>(() => damagedStore.Load());
        Assert.Throws<InvalidOperationException>(() => damagedStore.Persist(new AppSettings { IslandCompact = true }));
        Assert.Equal("{broken", File.ReadAllText(path));
        Assert.Equal(original, File.ReadAllBytes(contentPath));
    }

    [Fact]
    public async Task FailedBackgroundSettingsSaveReportsTheError()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "settings.json");
        var store = new SettingsStore(path, string.Empty);
        var settings = store.Load();
        store.Persist(settings);
        var failure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var service = new SettingsService(store, error => failure.TrySetResult(error));
        service.Queue(settings with { IslandCompact = true });
        var error = await failure.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(error is IOException or UnauthorizedAccessException, error.ToString());
    }

    [Fact]
    public void ClipboardMigratesAndIsolatesADamagedBlob()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        ClipboardItem[] originals = [new(Guid.NewGuid(), ClipKind.Text, "alpha", null, null, DateTimeOffset.UtcNow),
            new(Guid.NewGuid(), ClipKind.Text, "beta", null, null, DateTimeOffset.UtcNow, true)];
        File.WriteAllBytes(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(originals), null,
            DataProtectionScope.CurrentUser));
        var issues = new List<Exception>();
        Assert.Equal(2, new HistoryStore(path, issues.Add).Load().Count);
        Assert.False(File.Exists(path));
        File.WriteAllText(Path.Combine(temp.Path, "clipboard-items", originals[0].Id.ToString("N") + ".bin"), "corrupt");
        var remaining = new HistoryStore(path, issues.Add).Load();
        Assert.Equal(originals[1].Id, Assert.Single(remaining).Id);
        Assert.Single(issues);
    }

    [Fact]
    public void SavingClipboardAfterAReadFailureKeepsThePinnedItemRecoverable()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var store = new HistoryStore(path, _ => { });
        var pinned = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "pinned", null, null, DateTimeOffset.UtcNow, true).WithHash();
        var removable = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "remove", null, null, DateTimeOffset.UtcNow).WithHash();
        var newer = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "new", null, null, DateTimeOffset.UtcNow).WithHash();
        Assert.Empty(store.Load());
        store.Save([pinned, removable]);
        var directory = Path.Combine(temp.Path, "clipboard-items");
        var blob = Path.Combine(directory, pinned.Id.ToString("N") + ".bin");
        var original = File.ReadAllBytes(blob);
        var errors = new List<Exception>();
        var nextLaunch = new HistoryStore(path, errors.Add);
        using (File.Open(blob, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(removable.Id, Assert.Single(nextLaunch.Load()).Id);
            nextLaunch.Save([newer]);
        }
        Assert.Single(errors);
        Assert.Equal(original, File.ReadAllBytes(blob));
        Assert.False(File.Exists(Path.Combine(directory, removable.Id.ToString("N") + ".bin")));
        var recovered = new HistoryStore(path, errors.Add).Load();
        Assert.Equal(new[] { newer.Id, pinned.Id }, recovered.Select(item => item.Id));
        Assert.True(recovered[1].Pinned);
    }

    [Fact]
    public void InterruptedFirstClipboardSaveLeavesAnIndexForTheNextLaunch()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var directory = Path.Combine(temp.Path, "clipboard-items");
        var index = Path.Combine(directory, "index.json");
        var first = TextClip("first");
        var blocked = TextClip("blocked");
        Directory.CreateDirectory(BlobPath(directory, blocked));
        var store = new HistoryStore(path, _ => { });
        Assert.Empty(store.Load());
        Assert.False(File.Exists(index));

        var error = Record.Exception(() => store.Save([first, blocked]));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        var orphan = File.ReadAllBytes(BlobPath(directory, first));
        Assert.Empty(JsonSerializer.Deserialize<Guid[]>(File.ReadAllBytes(index))!);
        var reopened = new HistoryStore(path, _ => { });
        Assert.Empty(reopened.Load());
        var next = TextClip("next");
        reopened.Save([next]);
        Assert.Equal(next.Id, Assert.Single(new HistoryStore(path, _ => { }).Load()).Id);
        Assert.Equal(orphan, File.ReadAllBytes(BlobPath(directory, first)));
    }

    [Fact]
    public void InterruptedClipboardMigrationRetriesFromTheLegacyFile()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var directory = Path.Combine(temp.Path, "clipboard-items");
        var index = Path.Combine(directory, "index.json");
        var first = TextClip("first");
        var blocked = TextClip("blocked", pinned: true);
        var legacy = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new[] { first, blocked }), null,
            DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path, legacy);
        Directory.CreateDirectory(BlobPath(directory, blocked));

        var error = Record.Exception(() => new HistoryStore(path, _ => { }).Load());
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.True(File.Exists(BlobPath(directory, first)));
        Assert.False(File.Exists(index));
        Assert.Equal(legacy, File.ReadAllBytes(path));

        Directory.Delete(BlobPath(directory, blocked));
        var migrated = new HistoryStore(path, _ => { }).Load();
        Assert.Equal(new[] { first.Id, blocked.Id }, migrated.Select(item => item.Id));
        Assert.True(migrated[1].Pinned);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearUnpinnedAsksBeforeDeletingUnreadableClips(bool confirm)
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var directory = Path.Combine(temp.Path, "clipboard-items");
        var pinned = TextClip("pinned", pinned: true);
        var unpinned = TextClip("unpinned");
        var unread = TextClip("unread", pinned: true);
        new HistoryStore(path, _ => { }).Save([pinned, unpinned, unread]);
        var blob = BlobPath(directory, unread);
        var original = File.ReadAllBytes(blob);
        var store = new HistoryStore(path, _ => { });
        List<ClipboardItem> items;
        using (File.Open(blob, FileMode.Open, FileAccess.Read, FileShare.None))
            items = store.Load();
        Assert.True(store.HasUnreadItems);
        int prompts = 0;
        var deleteUnread = ClipboardFeature.ClearUnpinned(items, store.HasUnreadItems, () => { prompts++; return confirm; });
        Assert.Equal(1, prompts);
        Assert.Equal(confirm, deleteUnread);
        store.Save(items, deleteUnread);

        var reloaded = new HistoryStore(path, _ => { }).Load();
        Assert.Equal(confirm ? new[] { pinned.Id } : new[] { pinned.Id, unread.Id }, reloaded.Select(item => item.Id));
        Assert.False(File.Exists(BlobPath(directory, unpinned)));
        if (confirm)
            Assert.False(File.Exists(blob));
        else
            Assert.Equal(original, File.ReadAllBytes(blob));
    }

    [Fact]
    public void CleaningModePassesReleaseOfKeysHeldBeforeItStarted()
    {
        const int enter = 0x0D, escape = 0x1B, release = 0x80, injected = 0x10;
        var session = new CleaningModeFeature.Session(100, [enter, escape]);
        int stopped = 0;
        bool Filter(int key, int flags, long now = 10) => session.FilterKey(new(0, key, flags), now, () => stopped++);

        Assert.True(Filter(enter, 0));
        Assert.False(Filter(enter, release));
        Assert.True(Filter(escape, 0));
        Assert.False(Filter(escape, release));
        Assert.Equal(0, stopped);
        Assert.False(Filter(escape, injected));
        Assert.True(Filter(enter, 0));
        Assert.True(Filter(enter, release));
        Assert.True(Filter(escape, 0));
        Assert.True(Filter(escape, release));
        Assert.Equal(1, stopped);
        Assert.False(Filter(enter, 0, 100));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClipboardDeletionRecoveryRespectsTheCommittedIndex(bool lockIndex)
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var directory = Path.Combine(temp.Path, "clipboard-items");
        var index = Path.Combine(directory, "index.json");
        var journal = Path.Combine(directory, "pending-deletes.json");
        var unread = TextClip("unread", pinned: true);
        var blob = BlobPath(directory, unread);
        new HistoryStore(path, _ => { }).Save([unread]);
        var store = new HistoryStore(path, _ => { });
        using (File.Open(blob, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(store.Load());
        using (File.Open(lockIndex ? index : blob, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Record.Exception(() => store.Save([], deleteUnread: true));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }
        Assert.True(File.Exists(journal));
        var reloaded = new HistoryStore(path, _ => { }).Load();
        if (lockIndex)
            Assert.Equal(unread.Id, Assert.Single(reloaded).Id);
        else
            Assert.Empty(reloaded);
        Assert.Equal(lockIndex, File.Exists(blob));
        Assert.False(File.Exists(journal));
    }

    private static ClipboardItem TextClip(string text, bool pinned = false) =>
        new ClipboardItem(Guid.NewGuid(), ClipKind.Text, text, null, null, DateTimeOffset.UtcNow, pinned).WithHash();

    private static string BlobPath(string directory, ClipboardItem item) => Path.Combine(directory, item.Id.ToString("N") + ".bin");

    [Fact]
    public void InvalidClipboardIndexPreventsAllWrites()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "clipboard.bin");
        var item = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "keep", null, null, DateTimeOffset.UtcNow).WithHash();
        var store = new HistoryStore(path, _ => { });
        Assert.Empty(store.Load());
        store.Save([item]);
        var directory = Path.Combine(temp.Path, "clipboard-items");
        var index = Path.Combine(directory, "index.json");
        var blob = Path.Combine(directory, item.Id.ToString("N") + ".bin");
        var original = File.ReadAllBytes(blob);
        File.WriteAllText(index, "{broken");

        var nextLaunch = new HistoryStore(path, _ => { });
        Assert.ThrowsAny<JsonException>(() => nextLaunch.Load());
        Assert.Throws<InvalidOperationException>(() => nextLaunch.Save([]));
        Assert.Equal("{broken", File.ReadAllText(index));
        Assert.Equal(original, File.ReadAllBytes(blob));
    }

    [Fact]
    public void ClipboardRetentionSchedulesTheOldestUnpinnedItem()
    {
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        var pinned = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "pinned", null, null, now.AddDays(-10), true);
        var first = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "first", null, null, now.AddDays(-1).ToOffset(TimeSpan.FromHours(-6)));
        var next = new ClipboardItem(Guid.NewGuid(), ClipKind.Text, "next", null, null, now.AddHours(-1));
        List<ClipboardItem> items = [next, pinned, first];

        Assert.Null(ClipboardFeature.RetentionDeadline(items, 0));
        Assert.Equal(now, ClipboardFeature.RetentionDeadline(items, 1));
        Assert.Equal(0, ClipboardFeature.RemoveExpired(items, 1, now.AddTicks(-1)));
        Assert.Equal(1, ClipboardFeature.RemoveExpired(items, 1, now));
        Assert.Equal(now.AddHours(23), ClipboardFeature.RetentionDeadline(items, 1));
        Assert.Equal(1, ClipboardFeature.RemoveExpired(items, 1, now.AddHours(23)));
        Assert.Same(pinned, Assert.Single(items));
        Assert.Null(ClipboardFeature.RetentionDeadline(items, 1));
    }

    [Fact]
    public void AudioSnapshotRepresentsMicrophonesAcrossAllActiveInputs()
    {
        AudioSnapshot snapshot = new([], [], null, null, []);
        Assert.Null(snapshot.MicrophonesMuted);
        AudioEndpoint muted = new("1", "Mute", 1, Muted: true);
        AudioEndpoint live = new("2", "Live", 0.5f, Muted: false);
        Assert.False((snapshot with { Inputs = [muted, live], DefaultInput = muted.Id }).MicrophonesMuted);
        Assert.True((snapshot with { Inputs = [muted, live with { Muted = true }] }).MicrophonesMuted);
    }

    [Fact]
    public void GraphicsCaptureSelectsWholeWindowsAndPreservesTheScreenCopyOptions()
    {
        var frame = new System.Drawing.Rectangle(-360, 120, 600, 400);
        var clipped = new System.Drawing.Rectangle(-200, 120, 440, 400);
        var window = new IntPtr(0x1234);
        Assert.Equal("hwnd=4660", GraphicsCapture.WindowSelector(window, frame, frame, showPointer: false));
        Assert.Null(GraphicsCapture.WindowSelector(window, frame, clipped, showPointer: false));
        Assert.Null(GraphicsCapture.WindowSelector(window, frame, frame, showPointer: true));
        Assert.Null(GraphicsCapture.WindowSelector(IntPtr.Zero, frame, frame, showPointer: false));
        Assert.Null(GraphicsCapture.WindowSelector(window, System.Drawing.Rectangle.Empty, System.Drawing.Rectangle.Empty, showPointer: false));
    }

    [Fact]
    public void DownloadRankingTracksDeltaAndExpiry()
    {
        using var temp = new TemporaryDirectory();
        var now = DateTime.UtcNow;
        var pending = Path.Combine(temp.Path, "video.mp4.part");
        File.WriteAllText(pending, "file");
        var complete = Path.Combine(temp.Path, "report.txt");
        File.WriteAllText(complete, "done");
        File.SetLastWriteTimeUtc(pending, now.AddSeconds(-20));
        File.SetLastWriteTimeUtc(complete, now.AddSeconds(-5));
        var index = new DownloadIndex();
        var original = index.Update(temp.Path, true, [], now);
        Assert.True(original.Items[0].Active);
        Assert.Equal("video.mp4.part", original.Items[0].Name);
        Assert.False(index.Update(temp.Path, false, [], now.AddMinutes(2)).Items[0].Active);
        File.Delete(pending);
        Assert.Equal("report.txt", Assert.Single(index.Update(temp.Path, false, [pending], now).Items).Name);
    }

    [Fact]
    public void CalendarRecurrenceRetainsUtcAcrossDaylightSavingBoundaries()
    {
        using var temp = new TemporaryDirectory();
        var calendar = Path.Combine(temp.Path, "agenda.ics");
        File.WriteAllText(calendar, string.Join("\r\n", [
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Dako//Calendar Tests//EN",
            "BEGIN:VEVENT", "UID:dako-test", "DTSTAMP:20261001T000000Z", "DTSTART:20261031T160000Z",
            "DTEND:20261031T163000Z", "RRULE:FREQ=DAILY;COUNT=3", "SUMMARY:Recurring meeting", "END:VEVENT",
            "END:VCALENDAR", ""
        ]));
        var actual = IslandCalendar.ReadRange(calendar, new DateTime(2026, 10, 30), 7);
        Assert.Equal(3, actual.Count);
        Assert.All(actual, item => Assert.Equal(16, item.Start.ToUniversalTime().Hour));
        Assert.Equal(3, actual.Select(item => item.CountdownKey).Distinct().Count());
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("Dako.Tests-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
