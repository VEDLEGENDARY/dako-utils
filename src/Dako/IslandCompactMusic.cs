using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCompactMusic : Grid
{
    private const double InnerGap = 8;
    private readonly IslandCompactArtwork artwork = new();
    private readonly TextBlock title = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11,
        FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center };
    private readonly TextBlock artist = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 9,
        FontWeight = FontWeights.Medium, Foreground = Brushes.White, Opacity = .62, TextAlignment = TextAlignment.Center };
    private readonly Equalizer bars = new();
    private readonly Grid coverWing = new();
    private readonly Grid controls = new();
    private readonly ContentControl transport = new() { IsHitTestVisible = false, Opacity = 0 };
    private readonly Button open;
    private readonly Button right;
    private bool playing;
    private bool canToggle;
    private bool showsControl;
    private bool transportPlaying;
    private Color? currentTint;
    private readonly Action<bool> skip;
    private readonly IslandTrackMotion swipeMotion = new();
    private Point? gestureStart;
    private bool verticalDrag;
    private bool canPrevious;
    private bool canNext;

    internal IslandCompactMusic(double centerWidth, double height, Func<double, double, double> inset,
        Action openMusic, Action togglePlayback, Action<bool> skipTrack)
    {
        skip = skipTrack;
        Height = height;
        Visibility = Visibility.Collapsed;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(centerWidth) });
        ColumnDefinitions.Add(new ColumnDefinition());

        artwork.Margin = new Thickness(inset(IslandCompactArtwork.Side, IslandCompactArtwork.Radius), 0, InnerGap, 0);
        coverWing.Children.Add(artwork);
        var coverButton = CompactButton(coverWing, openMusic);
        AutomationProperties.SetName(coverButton, Text("IslandNowPlaying"));
        Children.Add(coverButton);

        var track = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
        track.RenderTransform = coverWing.RenderTransform = controls.RenderTransform = swipeMotion.Translation;
        track.Children.Add(title);
        artist.Margin = new Thickness(0, 1, 0, 0);
        track.Children.Add(artist);
        open = CompactButton(track, openMusic);
        SetColumn(open, 1);
        Children.Add(open);

        controls.Width = Equalizer.BarsWidth;
        controls.Height = Equalizer.BarsHeight;
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        controls.Margin = new Thickness(InnerGap, 0, inset(Equalizer.BarsHeight, Equalizer.BarWidth / 2), 0);
        controls.Children.Add(bars);
        controls.Children.Add(transport);
        right = CompactButton(controls, () => { if (canToggle) togglePlayback(); else openMusic(); });
        right.MouseEnter += (_, _) => RefreshControl();
        right.MouseLeave += (_, _) => RefreshControl();
        right.IsKeyboardFocusWithinChanged += (_, _) => RefreshControl();
        SetColumn(right, 2);
        Children.Add(right);
        PreviewMouseLeftButtonDown += (_, args) =>
        {
            var point = args.GetPosition(this);
            gestureStart = IsGestureSurface(point) ? point : null;
            verticalDrag = false;
        };
        PreviewMouseMove += (_, args) =>
        {
            if (gestureStart is { } start)
            {
                var movement = args.GetPosition(this) - start;
                if (Math.Abs(movement.Y) >= 4 && Math.Abs(movement.Y) >= 1.5 * Math.Abs(movement.X))
                    verticalDrag = true;
            }
        };
        PreviewMouseLeftButtonUp += (_, args) =>
        {
            var start = gestureStart;
            gestureStart = null;
            if (!verticalDrag && start is { } origin && SwipeDirection(args.GetPosition(this) - origin) is { } forward)
            {
                args.Handled = true;
                if (IsMouseCaptureWithin)
                    Mouse.Capture(null);
                TrySkip(forward);
            }
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) return;
            gestureStart = null;
            swipeMotion.Reset();
        };
    }

    internal static double WingWidth(double room) => room >= 44 ? Math.Min(room, 56) : 0;

    internal void Update(MediaSnapshot snapshot, double wing, bool liveSpectrum = false)
    {
        bars.Live = liveSpectrum;
        artwork.Show(snapshot.Artwork);
        title.Text = snapshot.Title;
        artist.Text = snapshot.Artist;
        artist.Visibility = string.IsNullOrWhiteSpace(snapshot.Artist) ? Visibility.Collapsed : Visibility.Visible;
        string label = string.IsNullOrWhiteSpace(snapshot.Artist) ? snapshot.Title : snapshot.Title + ", " + snapshot.Artist;
        AutomationProperties.SetName(open, label);
        open.ToolTip = label;
        playing = snapshot.Playing;
        canToggle = snapshot.CanToggle || (playing ? snapshot.CanPause : snapshot.CanPlay);
        canPrevious = snapshot.CanPrevious;
        canNext = snapshot.CanNext;
        coverWing.Visibility = wing > 0 ? Visibility.Visible : Visibility.Collapsed;
        right.Visibility = wing > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (snapshot.Tint != currentTint || transport.Content is null || transportPlaying != playing)
        {
            currentTint = snapshot.Tint;
            transportPlaying = playing;
            var tint = snapshot.Tint is { } color ? new SolidColorBrush(color) : Brushes.White;
            tint.Freeze();
            bars.Ink = tint;
            var icon = (System.Windows.Shapes.Path)IslandMusicCard.TransportIcon(playing ? "pause" : "play", compact: true);
            icon.Width = icon.Height = 16;
            icon.Fill = tint;
            transport.Content = icon;
        }
        AutomationProperties.SetName(right, Text(canToggle ? playing ? "IslandPause" : "IslandPlay" : "IslandNowPlaying"));
        RefreshControl();
    }

    internal static bool? SwipeDirection(Vector travel) => Math.Abs(travel.X) >= 40 &&
        Math.Abs(travel.X) >= 1.5 * Math.Abs(travel.Y) ? travel.X < 0 : null;

    private bool IsGestureSurface(Point point) => new Rect(RenderSize).Contains(point) &&
        !(showsControl && right.IsVisible && point.X >= ColumnDefinitions[0].ActualWidth + ColumnDefinitions[1].ActualWidth);

    internal bool HandleHorizontalWheel(Point screen, int delta, long now)
    {
        if (delta == 0 || !IsVisible || !IsGestureSurface(PointFromScreen(screen)))
            return false;
        if (swipeMotion.WheelDirection(delta, now) is { } forward)
            TrySkip(forward);
        return true;
    }

    private void TrySkip(bool forward)
    {
        if (forward ? !canNext : !canPrevious)
            return;
        skip(forward);
    }

    internal void ShowSkipFeedback(bool forward)
    {
        if (IsVisible)
            swipeMotion.Play(forward);
    }

    private void RefreshControl()
    {
        bool show = canToggle && (right.IsMouseOver || right.IsKeyboardFocusWithin);
        bars.Playing = playing && !show;
        if (show == showsControl)
            return;
        showsControl = show;
        SetOpacity(transport, show ? 1 : 0);
        SetOpacity(bars, show ? 0 : 1);
    }

    private static void SetOpacity(UIElement element, double value)
    {
        double current = element.Opacity;
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = value;
        if (SystemParameters.ClientAreaAnimation)
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(current, value, TimeSpan.FromSeconds(.15))
            {
                EasingFunction = IslandTiming.EaseOut,
                FillBehavior = FillBehavior.Stop
            });
    }

    private static Button CompactButton(FrameworkElement content, Action action)
    {
        var button = new Button { Content = content, ClipToBounds = true, Style = OverlayHost.ShellStyle("IslandDownloadFileButton") };
        button.Click += (_, _) => action();
        return button;
    }

    private sealed class Equalizer : FrameworkElement
    {
        private const int Count = 7;
        internal const double BarWidth = 1.8;
        internal const double BarsHeight = 16;
        internal const double BarsWidth = BarWidth * (Count + (Count - 1) * .85);
        private LoopbackSpectrum? spectrum;
        private MMDeviceEnumerator? devices;
        private readonly OutputEvents outputEvents;
        private string? outputId;
        private float[]? levels;
        private int redrawQueued;
        private int generation;
        private bool live;

        internal bool Live
        {
            set
            {
                if (live == value) return;
                live = value;
                UpdateMotion();
            }
        }
        private Brush ink = Brushes.White;
        private bool playing;

        internal Brush Ink { set { ink = value; InvalidateVisual(); } }
        internal bool Playing
        {
            set
            {
                if (playing == value) return;
                playing = value;
                UpdateMotion();
            }
        }

        internal Equalizer()
        {
            outputEvents = new OutputEvents(() => Dispatcher.InvokeAsync(RefreshOutput, DispatcherPriority.Background));
            IsHitTestVisible = false;
            IsVisibleChanged += (_, _) => UpdateMotion();
            Loaded += (_, _) =>
            {
                Theme.Environment.Changed += UpdateMotion;
                UpdateMotion();
            };
            Unloaded += (_, _) =>
            {
                Theme.Environment.Changed -= UpdateMotion;
                Stop();
            };
        }

        private void UpdateMotion()
        {
            if (!live || !playing || !IsVisible || !IsLoaded || !Theme.Environment.MotionOn)
            {
                Stop();
                return;
            }
            if (devices is not null)
                return;
            try
            {
                devices = new MMDeviceEnumerator();
                devices.RegisterEndpointNotificationCallback(outputEvents);
                RefreshOutput();
            }
            catch (Exception error)
            {
                Stop();
                SettingsStore.Log(error);
            }
        }

        private void RefreshOutput()
        {
            if (devices is not { } enumerator)
                return;
            try
            {
                using var device = enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                    ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : null;
                var id = device?.ID;
                if (AudioService.SameEndpoint(outputId, id))
                    return;
                StopCapture();
                outputId = id;
                if (device is null)
                    return;
                int revision = ++generation;
                spectrum = new LoopbackSpectrum(device, next =>
                {
                    if (revision != System.Threading.Volatile.Read(ref generation)) return;
                    System.Threading.Volatile.Write(ref levels, next);
                    if (System.Threading.Interlocked.Exchange(ref redrawQueued, 1) != 0) return;
                    Dispatcher.InvokeAsync(() =>
                    {
                        System.Threading.Interlocked.Exchange(ref redrawQueued, 0);
                        if (revision == generation) InvalidateVisual();
                    }, DispatcherPriority.Render);
                });
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
            }
        }

        private void Stop()
        {
            var enumerator = devices;
            devices = null;
            if (enumerator is not null)
            {
                using (enumerator)
                {
                    try { enumerator.UnregisterEndpointNotificationCallback(outputEvents); }
                    catch (Exception error) { SettingsStore.Log(error); }
                }
            }
            StopCapture();
        }

        private void StopCapture()
        {
            outputId = null;
            if (spectrum is null) return;
            System.Threading.Interlocked.Increment(ref generation);
            spectrum.Dispose();
            spectrum = null;
            levels = null;
            InvalidateVisual();
        }

        private sealed class OutputEvents(Action changed) : IMMNotificationClient
        {
            public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
            {
                if (flow == DataFlow.Render && role == Role.Multimedia)
                    changed();
            }

            public void OnDeviceStateChanged(string id, DeviceState state) { }
            public void OnDeviceAdded(string id) { }
            public void OnDeviceRemoved(string id) { }
            public void OnPropertyValueChanged(string id, PropertyKey key) { }
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var snapshot = System.Threading.Volatile.Read(ref levels);
            for (int index = 0; index < Count; index++)
            {
                double height = BarWidth + (BarsHeight - BarWidth) * (snapshot?[index] ?? 0);
                drawing.DrawRoundedRectangle(ink, null, new Rect(index * BarWidth * 1.85, (BarsHeight - height) / 2,
                    BarWidth, height), BarWidth / 2, BarWidth / 2);
            }
        }
    }
}

internal sealed class IslandCompactArtwork : Grid
{
    internal const double Side = 22;
    internal const double Radius = 5.88;
    private readonly Image artwork = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock fallback = new() { Text = "♫", FontSize = 12, Foreground = Brushes.Gray,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    internal IslandCompactArtwork()
    {
        Width = Height = Side;
        HorizontalAlignment = HorizontalAlignment.Left;
        Clip = new RectangleGeometry(new Rect(0, 0, Side, Side), Radius, Radius);
        Children.Add(artwork);
        Children.Add(fallback);
        Children.Add(new Border { BorderThickness = new Thickness(.5), CornerRadius = new CornerRadius(Radius),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)), IsHitTestVisible = false });
    }

    internal void Show(ImageSource? source)
    {
        if (artwork.Source != source)
            artwork.Source = source;
        fallback.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
    }
}
