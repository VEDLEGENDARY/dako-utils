using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dako.Controls;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using OcrLanguage = Windows.Globalization.Language;

namespace Dako;

internal sealed class CaptureFeature(HotkeyService hotkeys, Func<IntPtr> lastApp, Func<ShelfFeature?> shelf,
    InputHookService? input = null, Action? setupRecording = null, Func<bool>? islandShowsRecording = null) : IOpenableFeature
{
    internal const string Id = "screen-capture";
    private Window? menu;
    private Window? toolsMenu;
    private Window? output;
    private Window? recorder;
    private Window? scrolling;
    private Window? pinned;
    private Window? regionWatch;
    private DesktopRecording? recording;
    private CancellationTokenSource? export;
    private CancellationTokenSource? operation;
    private bool active;
    private bool recordingLive;
    private bool recordingFinishing;
    private Action? stopRecording;
    private RecordingClickFeedback? clickFeedback;
    private CaptureOptions captureOptions = new();
    private readonly CaptureThumbnails thumbnails = new();
    private IslandCaptureState? publishedState;
    private bool CaptureBusy => operation is not null || recordingFinishing;
    internal IslandCaptureState? State => active ? new(recordingLive, CaptureBusy) : null;
    internal event Action? StateChanged;
    internal DesktopRecording? LiveRecording => recordingLive ? recording : null;
    internal Task CaptureScreenshotAsync() => Run(CaptureAction.Area, null);
    internal async Task ToggleRecordingAsync()
    {
        if (!active || CaptureBusy) return;
        if (recordingLive) { stopRecording?.Invoke(); return; }
        if (recorder is not null) { recorder.Activate(); return; }
        await Run(CaptureAction.RecordArea, null, systemAudio: true);
    }

    public void Start(FeatureContext context)
    {
        active = true;
        context.Own(hotkeys.Register("capture.open", ShellStrings.Text("CaptureOpenToolbar"), 3, 0x53,
            () => { if (recordingLive) stopRecording?.Invoke(); else Open(); }));
        PublishState();
    }

    public void Dispose()
    {
        active = false;
        export?.Cancel();
        operation?.Cancel();
        scrolling?.Close();
        pinned?.Close();
        regionWatch?.Close();
        recorder?.Close();
        clickFeedback?.Dispose();
        clickFeedback = null;
        recording?.Dispose();
        recording = null;
        recordingLive = recordingFinishing = false;
        stopRecording = null;
        menu?.Close();
        toolsMenu?.Close();
        thumbnails.Clear();
        output?.Close();
        PublishState();
    }

    private void PublishState()
    {
        var state = State;
        if (state == publishedState) return;
        publishedState = state;
        StateChanged?.Invoke();
    }
    public FrameworkElement SettingsView => SettingsSchema.Command(ShellStrings.Text("CaptureOpenToolbar"), Open);

    public void Open()
    {
        if (menu is not null)
        {
            menu.Activate();
            return;
        }
        var display = Forms.Screen.FromPoint(Forms.Cursor.Position);
        var toolbar = CaptureToolbar.Create(display, captureOptions, input, (owner, options) =>
        {
            captureOptions = options;
            var action = options.Mode switch
            {
                CaptureToolbarMode.Screen => CaptureAction.Display,
                CaptureToolbarMode.Window => CaptureAction.Window,
                CaptureToolbarMode.RecordScreen => CaptureAction.RecordDisplay,
                CaptureToolbarMode.RecordArea => CaptureAction.RecordArea,
                _ => CaptureAction.Area
            };
            _ = Run(action, owner, options.SystemAudio, options.Microphone, options.ClickZoom,
                toolbarOptions: options, displayOverride: display);
        }, () =>
        {
            menu?.Close();
            UtilityUi.Show(toolsMenu, ShellStrings.Text("CaptureToolsTitle"), 400, 560, BuildMenu, window => toolsMenu = window);
        });
        menu = toolbar;
        toolbar.Closed += (_, _) => menu = null;
        toolbar.Show();
        toolbar.Activate();
    }

    private FrameworkElement BuildMenu(Window window)
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("FirstRunCapture"), 17));
        Add("Screenshot Area", CaptureAction.Area);
        Add("Screenshot Window", CaptureAction.Window);
        Add("Screenshot Display", CaptureAction.Display);
        Add("Scrolling Screenshot", CaptureAction.Scrolling);
        Add(ShellStrings.Text("RegionWatchTitle"), CaptureAction.Watch);
        var languages = new ComboBox { Margin = new Thickness(3, 4, 3, 2) };
        System.Windows.Automation.AutomationProperties.SetName(languages, "Text recognition language");
        var installed = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.OrderBy(item => item.DisplayName).ToArray();
        languages.Items.Add("Windows preferred language");
        foreach (var language in installed)
            languages.Items.Add(language.DisplayName);
        languages.SelectedIndex = 0;
        OcrLanguage? SelectedLanguage() => languages.SelectedIndex > 0 ? installed[languages.SelectedIndex - 1] : null;
        panel.Children.Add(languages);
        panel.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureCopyTextFromScreen"),
            () => _ = Run(CaptureAction.Text, window, recognitionLanguage: SelectedLanguage())));
        panel.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureReadTextFromImage"), () => _ = ReadTextFile(window, SelectedLanguage())));
        Add("Read QR from Screen", CaptureAction.Qr);
        panel.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureReadQRFromImage"), () => ReadQrFile(window)));
        panel.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureCreateQRCode"), OpenQrCreator));
        Add("Color Picker", CaptureAction.Color);
        var systemAudio = new CheckBox { Content = "Record system audio", Foreground = Dako.ThemeInk.Primary, IsChecked = true };
        var microphone = new CheckBox { Content = "Record microphone", Foreground = Dako.ThemeInk.Primary };
        var clickZoom = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureTrackClicksForAutomaticZoom"), false, _ => { });
        panel.Children.Add(systemAudio);
        panel.Children.Add(microphone);
        if (input is not null)
            panel.Children.Add(clickZoom);
        panel.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureRecordArea"), () => _ = Run(CaptureAction.RecordArea, window,
            systemAudio.IsChecked == true, microphone.IsChecked == true, clickZoom.IsChecked == true)));
        panel.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureRecordDisplay"), () => _ = Run(CaptureAction.RecordDisplay, window,
            systemAudio.IsChecked == true, microphone.IsChecked == true, clickZoom.IsChecked == true)));
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        void Add(string title, CaptureAction action) =>
            panel.Children.Add(UtilityUi.Button(title, () => _ = Run(action, window)));
    }

    private async Task Run(CaptureAction action, Window? owner, bool systemAudio = false, bool microphone = false,
        bool trackClicks = false, OcrLanguage? recognitionLanguage = null, CaptureOptions? toolbarOptions = null,
        Forms.Screen? displayOverride = null)
    {
        if (!active || operation is not null)
            return;
        if (action is CaptureAction.RecordArea or CaptureAction.RecordDisplay && !Ffmpeg.Available)
        {
            owner?.Close();
            if (setupRecording is not null) setupRecording();
            else DakoDialogs.Show(ShellStrings.Text("RecordingSupportMissing"), Program.AppName);
            return;
        }
        using var cancellation = new CancellationTokenSource();
        var display = displayOverride ?? Forms.Screen.FromPoint(Forms.Cursor.Position);
        var target = lastApp();
        bool showPointer = toolbarOptions?.ShowPointer == true;
        bool confirmRegion = action == CaptureAction.Area && toolbarOptions is not null;
        int delay = 1000 * (toolbarOptions?.Delay ?? 0);
        var destination = toolbarOptions?.Destination ?? captureOptions.Destination;
        try
        {
            operation = cancellation;
            PublishState();
            owner?.Close();
            if (action == CaptureAction.Window && !WindowService.Activate(target))
                throw new InvalidOperationException(ShellStrings.Text("CaptureOpenWindow"));
            await Task.Delay(190 + (confirmRegion ? 0 : delay), cancellation.Token);
            if (!active)
                return;

            if (action == CaptureAction.RecordDisplay)
            {
                await StartRecording(display.Bounds, systemAudio, microphone, trackClicks, cancellation.Token,
                    includeClickRipple: toolbarOptions?.IncludeClickRipple == true);
                return;
            }

            if (action == CaptureAction.Window)
            {
                var frame = WindowService.Bounds(target);
                var visible = Drawing.Rectangle.Intersect(frame, Forms.SystemInformation.VirtualScreen);
                if (visible.Width > 0 && visible.Height > 0)
                {
                    var image = await GraphicsCapture.GrabWindowAsync(target, frame, visible, showPointer, cancellation.Token);
                    if (active && !cancellation.IsCancellationRequested)
                        await PresentScreenshot(image, Forms.Screen.FromRectangle(visible), destination);
                }
                return;
            }

            if (action == CaptureAction.Display)
            {
                var displayShot = showPointer ? ScreenCapture.Grab(display.Bounds, true) :
                    await GraphicsCapture.GrabDisplayAsync(display, cancellation.Token);
                await PresentScreenshot(displayShot, display, destination);
                return;
            }

            var selection = await CaptureSelection.Select(display, action == CaptureAction.Color, cancellation.Token,
                confirm: confirmRegion);
            if (selection is null || !active)
                return;

            switch (action)
            {
                case CaptureAction.Area:
                    var screenshot = selection.Image;
                    if (confirmRegion && (delay > 0 || showPointer))
                    {
                        await Task.Delay(190 + delay, cancellation.Token);
                        screenshot = ScreenCapture.Grab(selection.Pixels, showPointer);
                    }
                    await PresentScreenshot(screenshot, display, destination, selection.Pixels);
                    break;
                case CaptureAction.Scrolling: BeginScrolling(selection, display, target); break;
                case CaptureAction.Watch: OpenRegionWatch(selection.Pixels); break;
                case CaptureAction.Text:
                    var recognized = await ScreenCapture.ReadText(selection.Image, recognitionLanguage);
                    if (active && !cancellation.IsCancellationRequested)
                        ShowText("Copy Text from Screen", recognized);
                    break;
                case CaptureAction.Qr: ShowText("Read QR from Screen", ScreenCapture.ReadQr(selection.Image) ?? ""); break;
                case CaptureAction.Color: ShowColor(selection.Image, selection.Pixels); break;
                case CaptureAction.RecordArea:
                    await Task.Delay(170, cancellation.Token);
                    if (active)
                        await StartRecording(selection.Pixels, systemAudio, microphone, trackClicks, cancellation.Token,
                            includeClickRipple: toolbarOptions?.IncludeClickRipple == true);
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(error.Message, ShellStrings.Text("ScreenCapture"));
        }
        finally
        {
            operation = null;
            PublishState();
        }
    }

    private async Task PresentScreenshot(BitmapSource image, Forms.Screen display, CaptureDestination destination,
        Drawing.Rectangle? origin = null)
    {
        string? path = null;
        try
        {
            if (destination == CaptureDestination.Clipboard)
                Clipboard.SetImage(image);
            else
                path = await Task.Run(() => CaptureFiles.Save(image, destination));
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (active) Edit(image);
            return;
        }
        if (active)
            thumbnails.Show(image, path, display, input, () => Edit(image), origin);
    }

    private void Edit(BitmapSource image)
    {
        output?.Close();
        Action<BitmapSource>? send = shelf() is null ? null : AddToShelf;
        var sharing = HttpsScreenshotShareProvider.FromEnvironment();
        UtilityUi.ShowDocument(Dako.ShellStrings.Text("IslandScreenshot"), 840, 600, window => ScreenshotEditor.Build(window, image, Pin, send, sharing),
            value => output = value);
    }

    private void AddToShelf(BitmapSource image)
    {
        var activeShelf = shelf() ?? throw new InvalidOperationException("Enable Shelf in Features to send screenshots.");
        activeShelf.AddScreenshot(image);
        activeShelf.Open();
    }

    private void Pin(BitmapSource image)
    {
        pinned?.Close();
        var scale = Math.Min(1, Math.Min(600.0 / image.PixelWidth, 420.0 / image.PixelHeight));
        var window = OverlayHost.Create("Pinned Screenshot", false, Math.Max(140, image.PixelWidth * scale), image.PixelHeight * scale + 40);
        var root = new DockPanel();
        var close = UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureUnpin"), window.Close);
        DockPanel.SetDock(close, Dock.Top);
        root.Children.Add(close);
        root.Children.Add(new Image { Source = image, Stretch = Stretch.Uniform });
        window.Content = root;
        window.Closed += (_, _) => pinned = null;
        pinned = window;
        window.Show();
    }

    private void BeginScrolling(CaptureSelectionResult selection, Forms.Screen display, IntPtr target)
    {
        if (scrolling is not null)
            scrolling.Close();
        if (target == IntPtr.Zero || (!WindowService.Activate(target) && WindowService.Foreground != target))
            throw new InvalidOperationException("Open the window you want to scroll, then try again.");

        var targetProcess = WindowService.ProcessId(target);
        var stitch = new ScrollingScreenshot(selection.Image);
        var window = OverlayHost.Create("Scrolling Screenshot", false, 400, 146);
        var body = new StackPanel { Margin = new Thickness(12) };
        var status = UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureScrollDownALittleLeaving"));
        body.Children.Add(status);
        var buttons = new WrapPanel();
        body.Children.Add(buttons);
        var add = new Button { Content = "Add View", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(2) };
        var automatic = new Button { Content = "Auto Scroll", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(2) };
        CancellationTokenSource? autoScroll = null;
        buttons.Children.Add(add);
        buttons.Children.Add(automatic);
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureFinish"), async () =>
        {
            try
            {
                var image = stitch.Render();
                window.Close();
                await PresentScreenshot(image, display, captureOptions.Destination);
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                if (scrolling == window)
                    status.Text = error.Message;
                else if (active)
                    DakoDialogs.Show(error.Message, ShellStrings.Text("ScreenCapture"));
            }
        }));
        buttons.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("SystemMenuCancel"), window.Close));
        bool IsOriginalWindow() => WindowService.Foreground == target && WindowService.ProcessId(target) == targetProcess;
        StitchResult AddFrame()
        {
            var result = stitch.Append(ScreenCapture.Grab(selection.Pixels));
            status.Text = result switch
            {
                StitchResult.Added => $"{stitch.Count} views · {stitch.Height}px tall",
                StitchResult.Unchanged => "Scroll down before adding another view.",
                StitchResult.Limit => "Capture limit reached. Finish to open the image.",
                _ => "Views did not align. Scroll back slightly and avoid fixed headers or animations."
            };
            return result;
        }
        add.Click += async (_, _) =>
        {
            add.IsEnabled = false;
            automatic.IsEnabled = false;
            try
            {
                window.Hide();
                await Task.Delay(120);
                if (scrolling != window)
                    return;
                if (!IsOriginalWindow())
                {
                    status.Text = "Return to the original window before adding a view.";
                    return;
                }
                AddFrame();
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = "Could not add this view.";
            }
            finally
            {
                if (scrolling == window)
                {
                    add.IsEnabled = true;
                    automatic.IsEnabled = true;
                    window.Show();
                }
            }
        };
        automatic.Click += async (_, _) =>
        {
            if (autoScroll is not null)
            {
                autoScroll.Cancel();
                return;
            }

            using var run = new CancellationTokenSource();
            autoScroll = run;
            automatic.Content = "Stop Auto Scroll";
            add.IsEnabled = false;
            try
            {
                while (scrolling == window && IsOriginalWindow())
                {
                    window.Hide();
                    await Task.Delay(100, run.Token);
                    using var step = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
                    step.CancelAfter(TimeSpan.FromSeconds(2));
                    var advanced = await Task.Run(() => AutomaticScroll.Advance(target, selection.Pixels, IsOriginalWindow, step.Token))
                        .WaitAsync(step.Token);
                    if (advanced != ScrollAdvance.Moved)
                    {
                        status.Text = advanced == ScrollAdvance.End ? "Reached the end. Choose Finish to open the image."
                            : "Auto Scroll is unavailable for this view. Add views manually.";
                        return;
                    }
                    await Task.Delay(250, run.Token);
                    if (!IsOriginalWindow())
                        break;
                    if (AddFrame() != StitchResult.Added)
                        return;
                    window.Show();
                    await Task.Delay(400, run.Token);
                }
                status.Text = "Return to the original window before adding a view.";
            }
            catch (OperationCanceledException) when (run.IsCancellationRequested)
            {
                status.Text = "Auto Scroll stopped. You can add more views or finish.";
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = "Auto Scroll is unavailable for this view. Add views manually.";
            }
            finally
            {
                autoScroll = null;
                if (scrolling == window)
                {
                    automatic.Content = "Auto Scroll";
                    add.IsEnabled = true;
                    window.Show();
                }
            }
        };
        window.Content = body;
        window.Closed += (_, _) =>
        {
            scrolling = null;
            autoScroll?.Cancel();
        };
        scrolling = window;
        window.Show();
        OverlayHost.Position(window, display.WorkingArea, false, display.WorkingArea.Right - 200);
    }

    private void ShowText(string title, string text)
    {
        if (!active)
            return;
        output?.Close();
        UtilityUi.Show(null, title, 460, 300, window =>
        {
            var panel = new DockPanel { Margin = new Thickness(13) };
            var copy = UtilityUi.Button(Dako.ShellStrings.Text("Copy"), () => Clipboard.SetText(text));
            var actions = new WrapPanel { IsEnabled = text.Length > 0 };
            actions.Children.Add(copy);
            actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureSaveText"), () =>
            {
                var save = new Microsoft.Win32.SaveFileDialog { FileName = "Recognized Text", Filter = "Text file|*.txt", DefaultExt = ".txt" };
                if (save.ShowDialog(window) == true)
                    File.WriteAllText(save.FileName, text);
            }));
            DockPanel.SetDock(actions, Dock.Bottom);
            panel.Children.Add(actions);
            panel.Children.Add(new TextBox { Text = text.Length == 0 ? "Nothing was recognized." : text, IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return panel;
        }, value => output = value);
    }

    private void OpenQrCreator()
    {
        output?.Close();
        UtilityUi.Show(null, Dako.ShellStrings.Text("UtilityCaptureCreateQRCode"), 450, 510, window =>
        {
            var panel = new DockPanel { Margin = new Thickness(14) };
            var controls = new StackPanel();
            DockPanel.SetDock(controls, Dock.Top);
            panel.Children.Add(controls);
            controls.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureTextOrLink")));
            var input = new TextBox { AcceptsReturn = true, MaxLength = 2000, MaxHeight = 82, MinHeight = 50,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            System.Windows.Automation.AutomationProperties.SetName(input, "Text or link");
            controls.Children.Add(input);
            var actions = new WrapPanel();
            controls.Children.Add(actions);
            var preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(5) };
            panel.Children.Add(preview);
            var saveButton = UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureSavePNG"), () =>
            {
                if (preview.Source is not BitmapSource image)
                    return;
                var save = new Microsoft.Win32.SaveFileDialog { FileName = "QR Code", Filter = "PNG image|*.png" };
                if (save.ShowDialog(window) == true)
                {
                    using var stream = File.Create(save.FileName);
                    ScreenCapture.WritePng(image, stream);
                }
            });
            var copyButton = UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureCopyImage"), () =>
            {
                if (preview.Source is BitmapSource image)
                    Clipboard.SetImage(image);
            });
            saveButton.IsEnabled = copyButton.IsEnabled = false;
            actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureGenerate"), () =>
            {
                preview.Source = CreateQr(input.Text);
                saveButton.IsEnabled = copyButton.IsEnabled = true;
            }));
            actions.Children.Add(copyButton);
            actions.Children.Add(saveButton);
            input.TextChanged += (_, _) =>
            {
                preview.Source = null;
                saveButton.IsEnabled = copyButton.IsEnabled = false;
            };
            return panel;
        }, value => output = value);
    }

    private async void ReadQrFile(Window owner)
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
            if (dialog.ShowDialog(owner) != true)
                return;
            var text = await Task.Run(() => DecodeQrFile(dialog.FileName));
            ShowText("QR Code", text ?? "");
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (active)
                DakoDialogs.Show(error.Message, Program.AppName);
        }
    }

    internal static string? DecodeQrFile(string path)
    {
        using var stream = File.OpenRead(path);
        return ScreenCapture.ReadQr(ReadImageFrame(stream));
    }

    internal static async Task<string> DecodeTextFile(string path, OcrLanguage? language)
    {
        using var stream = File.OpenRead(path);
        return await ScreenCapture.ReadText(ReadImageFrame(stream), language);
    }

    private async Task ReadTextFile(Window owner, OcrLanguage? language)
    {
        if (operation is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        try
        {
            operation = cancellation;
            PublishState();
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
            if (dialog.ShowDialog(owner) != true)
                return;
            var text = await Task.Run(() => DecodeTextFile(dialog.FileName, language), cancellation.Token);
            if (active && !cancellation.IsCancellationRequested)
                ShowText("Text from Image", text);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (active && !cancellation.IsCancellationRequested)
                DakoDialogs.Show(error.Message, ShellStrings.Text("ScreenCapture"));
        }
        finally
        {
            operation = null;
            PublishState();
        }
    }

    private static BitmapFrame ReadImageFrame(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
        var frame = decoder.Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > 32_000_000)
            throw new InvalidDataException("Choose an image under 32 megapixels.");
        return frame;
    }

    internal static BitmapSource CreateQr(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || System.Text.Encoding.UTF8.GetByteCount(text) > 2000)
            throw new ArgumentException("Enter text or a link of up to 2,000 UTF-8 bytes.", nameof(text));
        var writer = new ZXing.BarcodeWriterPixelData
        {
            Format = ZXing.BarcodeFormat.QR_CODE,
            Options = new ZXing.QrCode.QrCodeEncodingOptions { Width = 480, Height = 480, CharacterSet = "UTF-8", Margin = 4 }
        };
        var image = writer.Write(text);
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Pixels, image.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private void ShowColor(BitmapSource pixel, Drawing.Rectangle? origin)
    {
        var data = new byte[4];
        new FormatConvertedBitmap(pixel, PixelFormats.Bgra32, null, 0).CopyPixels(data, 4, 0);
        var (r, g, b) = (data[2], data[1], data[0]);
        var hex = $"#{r:X2}{g:X2}{b:X2}";
        var rgb = $"rgb({r}, {g}, {b})";
        var sample = Drawing.Color.FromArgb(r, g, b);
        var hsl = FormattableString.Invariant(
            $"hsl({sample.GetHue():0.##}, {sample.GetSaturation() * 100:0.##}%, {sample.GetBrightness() * 100:0.##}%)");
        output?.Close();
        var window = OverlayHost.Create(ShellStrings.Text("UtilityCaptureColorPicker"), true, 330, 175);
        output = window;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SizeToContent = SizeToContent.Height;
        Material.GlassHost.Apply(window, Material.GlassKind.Acrylic, Material.CornerTier.Region);
        OverlayHost.ExcludeFromCapture(window);
        var layout = new StackPanel { Margin = new Thickness(10) };
        var swatch = new Border { Height = 28, Background = new SolidColorBrush(Color.FromRgb(r, g, b)) };
        swatch.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        layout.Children.Add(swatch);
        string[] formats = [hex, rgb, hsl];
        var chips = new SegmentedControl { ItemsSource = new[] { "HEX", "RGB", "HSL" }, SelectedIndex = 0,
            Margin = new Thickness(0, 7, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(chips, ShellStrings.Text("UtilityCaptureColorPicker"));
        layout.Children.Add(chips);
        var reading = UtilityUi.Text(formats[0]);
        layout.Children.Add(reading);
        var actions = new WrapPanel();
        var copy = UtilityUi.Button(CopyLabel(), () => Clipboard.SetText(formats[Math.Max(0, chips.SelectedIndex)]));
        actions.Children.Add(copy);
        actions.Children.Add(UtilityUi.Button(ShellStrings.Text("UtilityCaptureCopyCSSColorDeclaration"), () => Clipboard.SetText($"color: {hex};")));
        actions.Children.Add(UtilityUi.Button(ShellStrings.Text("UtilityCaptureCopyXAMLBrush"), () => Clipboard.SetText($"<SolidColorBrush Color=\"{hex}\" />")));
        layout.Children.Add(actions);
        chips.SelectionChanged += (_, args) =>
        {
            if (args.OriginalSource != chips || chips.SelectedIndex < 0) return;
            reading.Text = formats[chips.SelectedIndex];
            copy.Content = CopyLabel();
            try { Clipboard.SetText(reading.Text); }
            catch (System.Runtime.InteropServices.ExternalException error) { SettingsStore.Log(error); }
        };
        window.Content = new Material.GlassSurface { Child = layout };
        window.PreviewKeyDown += (_, args) => { if (args.Key == Key.Escape) { args.Handled = true; window.Close(); } };
        window.Closed += (_, _) => { if (output == window) output = null; };
        window.ContentRendered += (_, _) =>
        {
            if (origin is { } source && CaptureFlight.Play(pixel, source, window, swatch)) return;
            Dako.Motion.MotionEffects.Enter(swatch);
        };
        var work = Forms.Screen.FromPoint(origin?.Location ?? Forms.Cursor.Position).WorkingArea;
        window.Loaded += (_, _) =>
        {
            OverlayHost.Position(window, work, false, work.Right - 186,
                gap: Math.Max(12, (int)Math.Ceiling((window.ActualHeight - window.Height) * VisualTreeHelper.GetDpi(window).DpiScaleY) + 12));
            chips.Focus();
        };
        window.Show();

        string CopyLabel() => string.Format(ShellStrings.Text("UtilityCaptureCopy"), formats[Math.Max(0, chips.SelectedIndex)]);
    }

    private void OpenRegionWatch(Drawing.Rectangle pixels)
    {
        if (regionWatch is { } visible)
        {
            visible.Activate();
            return;
        }
        UtilityUi.Show(null, ShellStrings.Text("RegionWatchTitle"), 410, 270, window =>
        {
            var watcher = new ScreenRegionWatch(window, pixels);
            window.Closed += (_, _) => watcher.Dispose();
            return watcher.CreateView();
        }, window => regionWatch = window);
    }

    private async Task StartRecording(Drawing.Rectangle area, bool systemAudio, bool microphone, bool trackClicks, CancellationToken cancellation,
        bool includeClickRipple = false)
    {
        if (recorder is not null)
        {
            recorder.Activate();
            return;
        }
        await RecordingPresence.Countdown(Forms.Screen.FromRectangle(area), cancellation);
        var hardware = await RecordingBackend.TryHardwareAsync(area, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var take = new DesktopRecording(area, systemAudio, microphone, trackClicks ? input : null, hardware);
        try
        {
            if (hardware is not null && !await take.IsRunningAsync(cancellation))
            {
                take.Dispose();
                take = new DesktopRecording(area, systemAudio, microphone, trackClicks ? input : null);
            }
        }
        catch
        {
            take.Dispose();
            throw;
        }
        clickFeedback = new RecordingClickFeedback(input, System.Windows.Threading.Dispatcher.CurrentDispatcher, includeClickRipple);
        recording = take;
        recordingLive = true;
        recordingFinishing = false;
        try
        {
            var recorderWindow = UtilityUi.Show(null, ShellStrings.Text("UtilityCaptureScreenRecorder"), 360, 170,
                BuildRecorder, value => recorder = value);
            var work = Forms.Screen.FromRectangle(area).WorkingArea;
            OverlayHost.Position(recorderWindow, work, false, work.Right - 190);
            PublishState();
        }
        catch
        {
            ReleaseRecording();
            recorder?.Close();
            throw;
        }

        FrameworkElement BuildRecorder(Window window)
        {
            OverlayHost.ExcludeFromCapture(window);
            var root = new StackPanel { Margin = new Thickness(13) };
            var status = UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureRecording"), 17);
            System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
            bool ready = false;
            bool exported = false;
            var save = new Button { Content = ShellStrings.Text("RecordingExportAction"), Visibility = Visibility.Collapsed,
                Margin = new Thickness(2) };
            save.SetResourceReference(FrameworkElement.StyleProperty, "ShellButton");
            save.SetResourceReference(FrameworkElement.MinHeightProperty, "Control.Standard");
            var presence = new RecordingPresence(() => stopRecording?.Invoke(), () => islandShowsRecording?.Invoke() != true);
            presence.Attach(() => take.Elapsed, take.MicrophoneTrack is { } microphoneTrack ? () => microphoneTrack.Peak : null);
            window.Loaded += (_, _) => presence.FocusStop();
            window.PreviewKeyDown += (_, key) =>
            {
                if (key.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || !presence.IsKeyboardFocusWithin) return;
                key.Handled = true;
                stopRecording?.Invoke();
            };
            root.Children.Add(presence);
            root.Children.Add(status);
            status.Visibility = Visibility.Collapsed;
            var trim = new RecordingTrimFields();
            trim.Panel.Visibility = Visibility.Collapsed;
            root.Children.Add(trim.Panel);
            window.Height = 105;
            var options = new StackPanel { Visibility = Visibility.Collapsed };
            var zoom = new ComboBox { ItemsSource = new[] { "100%", "125%", "150%", "200%" }, SelectedIndex = 0 };
            var clickZoom = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureAutomaticallyZoomAroundClicks"), trackClicks, enabled => zoom.IsEnabled = !enabled);
            zoom.IsEnabled = !trackClicks;
            var gifRate = new ComboBox { ItemsSource = new[] { "8 fps", "12 fps", "20 fps" }, SelectedIndex = 1 };
            System.Windows.Automation.AutomationProperties.SetName(zoom, "Center zoom");
            System.Windows.Automation.AutomationProperties.SetName(gifRate, "GIF frame rate");
            var blur = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureSoftenEntireVideoWithBlur"), false, _ => { });
            var region = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
            var regionBlur = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureBlurPartOfTheVideo"), false,
                enabled => region.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed);
            var left = AddRegionField("Left %", "0");
            var top = AddRegionField("Top %", "0");
            var width = AddRegionField("Width %", "25");
            var height = AddRegionField("Height %", "25");
            TextBox AddRegionField(string name, string initial)
            {
                var column = new StackPanel { Margin = new Thickness(0, 0, 8, 6) };
                column.Children.Add(UtilityUi.Text(name));
                var field = new TextBox { Text = initial, Width = 56, MaxLength = 3 };
                System.Windows.Automation.AutomationProperties.SetName(field, name);
                column.Children.Add(field);
                region.Children.Add(column);
                return field;
            }
            blur.Click += (_, _) =>
            {
                regionBlur.IsEnabled = blur.IsChecked != true;
                region.Visibility = blur.IsChecked != true && regionBlur.IsChecked == true
                    ? Visibility.Visible : Visibility.Collapsed;
            };
            var gray = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureGrayscale"), false, _ => { });
            var systemTrack = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureIncludeSystemAudioInMP"), systemAudio, _ => { });
            var micTrack = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilityCaptureIncludeMicrophoneInMP"), microphone, _ => { });
            options.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureCenterZoom")));
            options.Children.Add(zoom);
            if (trackClicks)
                options.Children.Add(clickZoom);
            options.Children.Add(blur);
            options.Children.Add(regionBlur);
            options.Children.Add(region);
            options.Children.Add(gray);
            if (systemAudio) options.Children.Add(systemTrack);
            if (microphone) options.Children.Add(micTrack);
            options.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureGIFFrameRate")));
            options.Children.Add(gifRate);
            root.Children.Add(options);
            var cancelExport = UtilityUi.Button(Dako.ShellStrings.Text("UtilityCaptureCancelExport"), () => export?.Cancel());
            cancelExport.Visibility = Visibility.Collapsed;
            root.Children.Add(cancelExport);
            root.Children.Add(save);
            var close = UtilityUi.Button(ShellStrings.Text("WindowCaptionClose"), window.Close);
            close.Visibility = Visibility.Collapsed;
            root.Children.Add(close);
            stopRecording = () => { if (!ready) _ = FinishOrExportAsync(); };
            save.Click += (_, _) => _ = FinishOrExportAsync();
            bool discardConfirmed = false;
            bool confirmingDiscard = false;
            window.Closing += async (_, args) =>
            {
                if (recording != take || exported || !active || discardConfirmed) return;
                args.Cancel = true;
                if (confirmingDiscard) return;
                confirmingDiscard = true;
                try
                {
                    discardConfirmed = await DakoDialogs.Confirm(window, ShellStrings.Text("DialogDiscardRecording"), window.Title);
                    if (discardConfirmed && window.IsVisible) window.Close();
                }
                finally { confirmingDiscard = false; }
            };
            window.Closed += (_, _) => ReleaseRecording();
            async Task FinishOrExportAsync()
            {
                if (recording != take || !save.IsEnabled) return;
                save.IsEnabled = false;
                bool focusReview = false;
                try
                {
                    if (!ready)
                    {
                        clickFeedback?.Dispose();
                        clickFeedback = null;
                        recordingFinishing = true;
                        PublishState();
                        presence.Visibility = Visibility.Collapsed;
                        status.Visibility = Visibility.Visible;
                        SetStatus(ShellStrings.Text("RecordingStopping"));
                        await take.FinishAsync();
                        if (recording != take) return;
                        ready = true;
                        recordingLive = false;
                        trim.Panel.Visibility = Visibility.Visible;
                        options.Visibility = Visibility.Visible;
                        save.Visibility = close.Visibility = Visibility.Visible;
                        var screen = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
                        window.Height = Math.Min(490 + (systemAudio ? 26 : 0) + (microphone ? 26 : 0) + (trackClicks ? 26 : 0),
                            Math.Max(105, screen.Height / VisualTreeHelper.GetDpi(window).DpiScaleY - 32));
                        OverlayHost.Position(window, screen, false, screen.Right - 190);
                        var elapsed = take.Elapsed.ToString(@"h\:mm\:ss", CultureInfo.CurrentCulture);
                        var message = string.Format(ShellStrings.Text("RecordingReadyElapsed"), elapsed);
                        if (take.AudioWarning is { } warning)
                            message += $"\n{warning}";
                        SetStatus(message);
                        focusReview = true;
                        return;
                    }
                    if (!trim.TryRead(out var range))
                    {
                        SetStatus(ShellStrings.Text("RecordingInvalidTrim"));
                        return;
                    }
                    RecordingBlurRegion? blurRegion = null;
                    if (blur.IsChecked != true && regionBlur.IsChecked == true)
                    {
                        if (!int.TryParse(left.Text, out var x) || !int.TryParse(top.Text, out var y) ||
                            !int.TryParse(width.Text, out var w) || !int.TryParse(height.Text, out var h) ||
                            (blurRegion = new(x, y, w, h)).Valid == false)
                        {
                            SetStatus(ShellStrings.Text("RecordingInvalidBlur"));
                            return;
                        }
                    }
                    var dialog = new Microsoft.Win32.SaveFileDialog
                    {
                        Filter = "MP4 video (*.mp4)|*.mp4|Animated GIF (*.gif)|*.gif",
                        FileName = $"Recording {DateTime.Now:yyyy-MM-dd HH-mm-ss}"
                    };
                    if (dialog.ShowDialog(window) == true)
                    {
                        using var cancellation = new CancellationTokenSource();
                        export = cancellation;
                        options.IsEnabled = false;
                        trim.Panel.IsEnabled = false;
                        cancelExport.Visibility = Visibility.Visible;
                        SetStatus(ShellStrings.Text("RecordingSaving"));
                        var edit = new RecordingExportOptions(
                            zoom.SelectedIndex switch { 1 => 125, 2 => 150, 3 => 200, _ => 100 },
                            blur.IsChecked == true, gray.IsChecked == true, systemTrack.IsChecked == true,
                            micTrack.IsChecked == true, gifRate.SelectedIndex switch { 0 => 8, 2 => 20, _ => 12 },
                            blurRegion, clickZoom.IsChecked == true);
                        await take.ExportAsync(dialog.FileName, cancellation.Token, range, edit);
                        exported = !cancellation.IsCancellationRequested;
                        SetStatus(ShellStrings.Text("RecordingSaved"));
                    }
                    else
                        SetStatus(ShellStrings.Text("RecordingReadyToSave"));
                }
                catch (Exception error) when (!ready)
                {
                    SettingsStore.Log(error);
                    if (recording == take)
                    {
                        take.Dispose();
                        recordingLive = false;
                        stopRecording = null;
                        close.Visibility = Visibility.Visible;
                        SetStatus(error.Message);
                    }
                }
                catch (OperationCanceledException) { SetStatus(ShellStrings.Text("RecordingExportCanceled")); }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    if (recording == take) SetStatus(error.Message);
                }
                finally
                {
                    if (recording == take)
                    {
                        recordingFinishing = false;
                        PublishState();
                        export = null;
                        cancelExport.Visibility = Visibility.Collapsed;
                        options.IsEnabled = true;
                        trim.Panel.IsEnabled = true;
                        save.IsEnabled = true;
                        if (focusReview && window.IsActive) save.Focus();
                    }
                }
            }

            void SetStatus(string message)
            {
                status.Text = message;
                AccessibilityAnnouncements.Live(status);
            }
            return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        void ReleaseRecording()
        {
            if (recording != take) return;
            var previousExport = export;
            export = null;
            previousExport?.Cancel();
            clickFeedback?.Dispose();
            clickFeedback = null;
            recording = null;
            recordingLive = recordingFinishing = false;
            stopRecording = null;
            take.Dispose();
            PublishState();
        }
    }

    private sealed class RecordingTrimFields
    {
        private readonly TextBox start = new() { Text = "0", Margin = new Thickness(2), MaxLength = 14 };
        private readonly TextBox end = new() { Margin = new Thickness(2), MaxLength = 14 };
        internal System.Windows.Controls.Primitives.UniformGrid Panel { get; } = new() { Columns = 2, Visibility = Visibility.Collapsed };

        internal RecordingTrimFields()
        {
            Panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureStartSeconds")));
            Panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCaptureEndBlankForFullLength")));
            Panel.Children.Add(start);
            Panel.Children.Add(end);
            System.Windows.Automation.AutomationProperties.SetName(start, "Recording start time in seconds");
            System.Windows.Automation.AutomationProperties.SetName(end, "Recording end time in seconds");
        }

        internal bool TryRead(out RecordingRange? range)
        {
            range = null;
            if (!TryParse(start.Text, out var from) || from < TimeSpan.Zero)
                return false;
            TimeSpan? until = null;
            if (!string.IsNullOrWhiteSpace(end.Text))
            {
                if (!TryParse(end.Text, out var stop) || stop <= from)
                    return false;
                until = stop;
            }
            range = new(from, until);
            return true;
        }

        private static bool TryParse(string text, out TimeSpan value)
        {
            value = default;
            if (!double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite |
                NumberStyles.AllowTrailingWhite, CultureInfo.CurrentCulture, out var seconds) ||
                !double.IsFinite(seconds) || seconds < 0 || seconds >= TimeSpan.MaxValue.TotalSeconds)
                return false;
            value = TimeSpan.FromSeconds(seconds);
            return true;
        }
    }

    private enum CaptureAction { Area, Window, Display, Scrolling, Watch, Text, Qr, Color, RecordArea, RecordDisplay }
}
