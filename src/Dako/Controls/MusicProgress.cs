using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class MusicProgress : DockPanel
{
    private readonly ModuleSlider timeline = new() { Minimum = 0, SmallChange = 5, LargeChange = 15 };
    private readonly RollingText elapsed = new(fontSize: 11, lineHeight: 15, announceChanges: false);
    private readonly RollingText remaining = new(fontSize: 11, lineHeight: 15, announceChanges: false);
    private readonly ColorSpring accent;
    private MediaSnapshot? snapshot;
    private MediaSnapshot? scrubTrack;
    private bool updating;
    private IDisposable? clock;
    internal event Action<MediaSnapshot, long>? Seek;

    public MusicProgress()
    {
        accent = new ColorSpring(this, ThemeInk.Color("Accent"));
        accent.Brush.Changed += (_, _) => timeline.AccentInk = accent.Brush;
        timeline.AccentInk = accent.Brush;
        AutomationProperties.SetName(timeline, ShellStrings.Text("IslandPlaybackProgress"));
        elapsed.VerticalAlignment = remaining.VerticalAlignment = VerticalAlignment.Center;
        elapsed.MinWidth = remaining.MinWidth = 34;
        timeline.Margin = new Thickness(7, 0, 7, 0);
        SetDock(remaining, Dock.Right);
        Children.Add(remaining);
        Children.Add(elapsed);
        Children.Add(timeline);
        timeline.PreviewMouseLeftButtonDown += (_, _) => scrubTrack = snapshot;
        timeline.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (scrubTrack is { } target) Commit(target);
            scrubTrack = null;
        };
        timeline.LostMouseCapture += (_, _) => scrubTrack = null;
        timeline.ValueChanged += (_, _) =>
        {
            UpdateLabels();
            if (!updating && scrubTrack is null && !timeline.IsMouseCaptureWithin && snapshot is { } target) Commit(target);
        };
        timeline.MouseMove += (_, e) =>
        {
            if (timeline.ActualWidth > 0 && timeline.IsEnabled)
                timeline.ToolTip = DisplayTime(timeline.Maximum * Math.Clamp(e.GetPosition(timeline).X / timeline.ActualWidth, 0, 1));
        };
        Loaded += (_, _) => ResetClock();
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => ResetClock();
    }

    internal void Update(MediaSnapshot? next, bool pending)
    {
        snapshot = next;
        Visibility = next is { Progress.Duration: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (scrubTrack is not null && !SameTrack(scrubTrack, next))
        {
            scrubTrack = null;
            if (timeline.IsMouseCaptureWithin && Mouse.Captured is UIElement captured) captured.ReleaseMouseCapture();
        }
        timeline.IsEnabled = next?.CanSeek == true && !pending;
        if (next is not null) accent.Retarget(Theme.Environment.ContrastActive ? ThemeInk.Color("Accent") : next.Tint ?? ThemeInk.Color("Accent"));
        Render();
        ResetClock();
    }

    private void ResetClock()
    {
        if (IsLoaded && IsVisible && snapshot?.Playing == true && snapshot.Progress.Duration > 0)
            clock ??= UiScheduler.Current.Every(Dispatcher, TimeSpan.FromSeconds(1), Render);
        else Stop();
    }

    private void Stop() { clock?.Dispose(); clock = null; }

    private void Render()
    {
        if (snapshot is not { Progress: var position } || position.Duration <= 0 || scrubTrack is not null) return;
        updating = true;
        try
        {
            timeline.Maximum = position.Duration;
            if (!timeline.IsMouseCaptureWithin) timeline.Value = position.Elapsed(DateTimeOffset.UtcNow);
            UpdateLabels();
        }
        finally { updating = false; }
    }

    private void UpdateLabels()
    {
        elapsed.Update(DisplayTime(timeline.Value), false);
        remaining.Update("−" + DisplayTime(Math.Max(0, timeline.Maximum - timeline.Value)), true);
    }

    private void Commit(MediaSnapshot target)
    {
        if (!timeline.IsEnabled || !target.CanSeek || !SameTrack(target, snapshot)) return;
        if (target.Progress.SeekTicks(timeline.Value) is { } ticks) Seek?.Invoke(target, ticks);
    }

    private static bool SameTrack(MediaSnapshot first, MediaSnapshot? second) =>
        second is not null && first.Session == second.Session && first.Title == second.Title && first.Artist == second.Artist;

    private static string DisplayTime(double seconds)
    {
        var whole = (long)seconds;
        return whole >= 3600 ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}" : $"{whole / 60}:{whole % 60:00}";
    }
}
