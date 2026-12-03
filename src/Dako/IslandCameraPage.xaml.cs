using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Threading;
using Dako.Motion;
using System.Windows;
using System.Windows.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal partial class IslandCameraPage : UserControl, IIslandPage
{
    private readonly Func<AppSettings> read;
    private readonly Action<AppSettings> save;
    private IslandCamera? camera;
    private IDisposable? noFrames;
    private Action<TimeSpan>? renderFrame;
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(8);
    private bool active;
    private bool scanning;
    private bool canStart;
    private int activation;

    FrameworkElement IIslandPage.View => this;

    internal IslandCameraPage(Func<AppSettings> read, Action<AppSettings> save)
    {
        this.read = read;
        this.save = save;
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (!IsVisible && camera is not null) StopPreview("IslandCameraOff"); };
        UpdateControls();
        SetStatus("IslandCameraOff");
    }

    public void Activate()
    {
        if (active) return;
        active = true;
        _ = ReadDevicesAsync();
    }

    public void Deactivate()
    {
        if (!active) return;
        active = false;
        activation++;
        scanning = false;
        canStart = false;
        StopPreview("IslandCameraOff");
    }

    private void ChooseDevice(object sender, SelectionChangedEventArgs args)
    {
        if (active && !scanning && Devices.SelectedItem is IslandCameraDevice selected)
        {
            save(read() with { IslandCameraDevice = selected.Id });
            SetStatus("IslandCameraOff");
        }
    }

    private void RefreshDevices(object sender, RoutedEventArgs args) => _ = ReadDevicesAsync();

    private async void ToggleCapture(object sender, RoutedEventArgs args)
    {
        if (!active) return;
        if (camera is not null)
        {
            StopPreview("IslandCameraOff");
            return;
        }

        var session = new IslandCamera();
        camera = session;
        UpdateControls();
        SetStatus("IslandCameraOpening");
        session.Failed += code => Dispatcher.InvokeAsync(() =>
        {
            if (camera == session)
                ShowFailure(new COMException("Windows stopped the camera capture.", code));
        });
        try
        {
            await session.StartAsync((Devices.SelectedItem as IslandCameraDevice)?.Id);
            if (camera != session) return;
            int queued = 0;
            var lastFrame = System.Diagnostics.Stopwatch.GetTimestamp();
            Action<TimeSpan> show = null!;
            show = _ =>
            {
                MotionClock.Current.Stop(show);
                Interlocked.Exchange(ref queued, 0);
                if (camera != session || !IsVisible) return;
                try
                {
                    if (session.LatestFrame() is not { } frame) return;
                    lastFrame = System.Diagnostics.Stopwatch.GetTimestamp();
                    bool first = Preview.Source is null;
                    if (!ReferenceEquals(Preview.Source, frame)) Preview.Source = frame;
                    Preview.Visibility = Visibility.Visible;
                    StatusCard.Visibility = Visibility.Collapsed;
                    if (first) MotionEffects.Enter(Preview);
                }
                catch (Exception error) { ShowFailure(error); }
            };
            renderFrame = show;
            session.FrameAvailable += QueueFrame;
            QueueFrame();
            WatchFrames();

            void QueueFrame()
            {
                if (Interlocked.Exchange(ref queued, 1) != 0 || Dispatcher.HasShutdownStarted) return;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (camera == session && IsVisible) MotionClock.Current.Start(show);
                    else Interlocked.Exchange(ref queued, 0);
                }, DispatcherPriority.Render);
            }

            void WatchFrames()
            {
                if (camera != session) return;
                var remaining = FrameTimeout - System.Diagnostics.Stopwatch.GetElapsedTime(lastFrame);
                if (remaining <= TimeSpan.Zero) StopPreview("IslandCameraNoFrames");
                else noFrames = UiScheduler.Current.After(Dispatcher, remaining, WatchFrames);
            }
        }
        catch (Exception error)
        {
            if (camera == session)
                ShowFailure(error);
        }
    }

    private async Task ReadDevicesAsync()
    {
        if (!active || scanning || camera is not null)
            return;
        int current = activation;
        scanning = true;
        UpdateControls();
        try
        {
            var available = await IslandCamera.DevicesAsync();
            if (!active || activation != current) return;
            var preferred = read().IslandCameraDevice;
            var defaultCamera = new IslandCameraDevice(Text("IslandCameraDefault"), null);
            Devices.ItemsSource = new[] { defaultCamera }.Concat(available).ToArray();
            var match = preferred is null ? null : available.FirstOrDefault(device =>
                string.Equals(device.Id, preferred, StringComparison.OrdinalIgnoreCase));
            Devices.SelectedItem = match ?? defaultCamera;
            canStart = available.Length > 0;
            SetStatus(!canStart ? "IslandCameraNoDevices" : preferred is not null && match is null
                ? "IslandCameraPreferredMissing" : "IslandCameraOff");
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (!active || activation != current) return;
            canStart = true;
            SetStatus("IslandCameraUnavailable");
        }
        finally
        {
            if (activation == current)
            {
                scanning = false;
                UpdateControls();
            }
        }
    }

    private void ShowFailure(Exception error)
    {
        const int accessDenied = unchecked((int)0x80070005);
        SettingsStore.Log(error);
        bool denied = error is UnauthorizedAccessException || error.HResult == accessDenied;
        StopPreview(denied ? "IslandCameraDenied" : "IslandCameraUnavailable");
        PrivacyButton.Visibility = denied ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StopPreview(string status)
    {
        noFrames?.Dispose();
        noFrames = null;
        if (renderFrame is { } tick) MotionClock.Current.Stop(tick);
        renderFrame = null;
        var stop = camera;
        camera = null;
        try { stop?.Dispose(); }
        catch (Exception error) { SettingsStore.Log(error); }
        Preview.Source = null;
        Preview.Visibility = Visibility.Collapsed;
        SetStatus(status);
        UpdateControls();
    }

    private void SetStatus(string key)
    {
        StatusText.Text = Text(key);
        StatusCard.Visibility = Visibility.Visible;
        PrivacyButton.Visibility = Visibility.Collapsed;
    }

    private void UpdateControls()
    {
        bool idle = active && !scanning && camera is null;
        RefreshButton.IsEnabled = idle;
        Devices.IsEnabled = idle && canStart;
        CaptureToggle.IsEnabled = active && (camera is not null || (canStart && !scanning));
        CaptureToggle.Content = Text(camera is null ? "IslandCameraStart" : "IslandCameraStop");
    }

    private void OpenPrivacy(object sender, RoutedEventArgs args) => PermissionGuide.Open(Capability.Camera, "ms-settings:privacy-webcam");
}
