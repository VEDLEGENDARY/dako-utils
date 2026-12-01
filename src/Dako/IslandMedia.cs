using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows;
using Windows.Media.Control;

namespace Dako;

internal sealed class IslandMedia
{
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private bool disabled;
    private int watchRevision;
    private Action? changed;
    private GlobalSystemMediaTransportControlsSession? watchedSession;
    private bool watchingManager;

    internal async Task WatchAsync(Action notify, Func<bool> visible)
    {
        int revision = ++watchRevision;
        if (disabled)
            return;
        try
        {
            manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (revision != watchRevision || !visible())
                return;
            changed = notify;
            manager.CurrentSessionChanged += CurrentSessionChanged;
            manager.SessionsChanged += SessionsChanged;
            watchingManager = true;
            notify();
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            disabled = error is UnauthorizedAccessException;
            SettingsStore.Log(error);
        }
    }

    internal void StopWatching()
    {
        watchRevision++;
        changed = null;
        WatchSession(null);
        if (watchingManager && manager is not null)
        {
            manager.CurrentSessionChanged -= CurrentSessionChanged;
            manager.SessionsChanged -= SessionsChanged;
            watchingManager = false;
        }
    }

    private void WatchSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (watchedSession == session)
            return;
        if (watchedSession is { } previous)
        {
            previous.MediaPropertiesChanged -= MediaChanged;
            previous.PlaybackInfoChanged -= PlaybackChanged;
            previous.TimelinePropertiesChanged -= TimelineChanged;
        }
        watchedSession = session;
        if (session is not null)
        {
            session.MediaPropertiesChanged += MediaChanged;
            session.PlaybackInfoChanged += PlaybackChanged;
            session.TimelinePropertiesChanged += TimelineChanged;
        }
    }

    private void CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => changed?.Invoke();
    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) => changed?.Invoke();
    private void MediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => changed?.Invoke();
    private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => changed?.Invoke();
    private void TimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => changed?.Invoke();
    private long nextArtworkRetry;
    private BitmapImage? tintArtwork;
    private Color? artworkTint;

    internal async Task<MediaSnapshot?> ReadAsync(GlobalSystemMediaTransportControlsSession? previous = null,
        BitmapImage? previousArtwork = null, string? previousTitle = null, string? previousArtist = null)
    {
        if (disabled)
            return null;
        try
        {
            manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();
            if (session is null && previous is not null)
                session = FindPreviousSession(manager.GetSessions(), previous.SourceAppUserModelId);
            if (watchingManager)
                WatchSession(session);
            if (session is null)
                return null;

            var media = await session.TryGetMediaPropertiesAsync();
            var artwork = previousArtwork;
            var sourceId = session.SourceAppUserModelId;
            var title = string.IsNullOrWhiteSpace(media.Title) ? sourceId : media.Title;
            // One application can expose multiple sessions with identical track metadata.
            var sameSource = session == previous || previous is not null &&
                string.Equals(sourceId, previous.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase) &&
                FindPreviousSession(manager.GetSessions(), sourceId) is not null;
            var trackChanged = !sameSource || title != previousTitle || media.Artist != previousArtist;
            if (trackChanged)
            {
                artwork = null;
                nextArtworkRetry = 0;
            }
            if (artwork is null && media.Thumbnail is { } thumbnail && Environment.TickCount64 >= nextArtworkRetry)
            {
                nextArtworkRetry = Environment.TickCount64 + 5000;
                try
                {
                    using var source = await thumbnail.OpenReadAsync();
                    using var stream = WindowsRuntimeStreamExtensions.AsStreamForRead(source);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.DecodePixelWidth = 128;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    artwork = bitmap;
                }
                catch (Exception error) when (error is IOException or COMException or NotSupportedException
                    or UnauthorizedAccessException or FormatException)
                {
                    SettingsStore.Log(error);
                }
            }

            var playback = session.GetPlaybackInfo();
            if (playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)
                return null;
            var controls = playback.Controls;
            var timeline = session.GetTimelineProperties();
            var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var rate = playing ? playback.PlaybackRate ?? 1d : 0d;
            var progress = new MediaProgress(timeline.StartTime, timeline.EndTime, timeline.Position, timeline.LastUpdatedTime, rate);
            if (!ReferenceEquals(tintArtwork, artwork))
            {
                tintArtwork = artwork;
                artworkTint = ReadArtworkTint(artwork);
            }
            return new MediaSnapshot(session, title, media.Artist, playing,
                artwork, controls.IsPreviousEnabled, controls.IsNextEnabled, controls.IsPlayEnabled, controls.IsPauseEnabled,
                controls.IsPlayPauseToggleEnabled, progress)
                { Tint = artworkTint, CanSeek = controls.IsPlaybackPositionEnabled };
        }
        catch (Exception error) when (error is UnauthorizedAccessException or COMException)
        {
            disabled = error is UnauthorizedAccessException;
            return null;
        }
    }

    internal static Color? ReadArtworkTint(BitmapSource? artwork)
    {
        if (artwork is null)
            return null;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.Fant);
        using (var drawing = visual.RenderOpen())
            drawing.DrawImage(artwork, new Rect(0, 0, 1, 1));
        var reduced = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
        reduced.Render(visual);
        var pixel = new byte[4];
        reduced.CopyPixels(pixel, 4, 0);
        double high = Math.Max(pixel[0], Math.Max(pixel[1], pixel[2])) / 255d;
        double low = Math.Min(pixel[0], Math.Min(pixel[1], pixel[2])) / 255d;
        if (high <= .05 || (high - low) / high < .12)
            return null;
        byte Stretch(byte channel) => (byte)Math.Round(Math.Clamp((channel / 255d - low) / (high - low) * .86 + .06, 0, 1) * 255);
        return Color.FromRgb(Stretch(pixel[2]), Stretch(pixel[1]), Stretch(pixel[0]));
    }

    internal static GlobalSystemMediaTransportControlsSession? FindPreviousSession(
        IEnumerable<GlobalSystemMediaTransportControlsSession> sessions, string sourceId)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
            return null;
        var matches = sessions.Where(session => string.Equals(session.SourceAppUserModelId, sourceId, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}

internal sealed record MediaSnapshot(GlobalSystemMediaTransportControlsSession Session, string Title,
    string Artist, bool Playing, BitmapImage? Artwork, bool CanPrevious, bool CanNext, bool CanPlay, bool CanPause,
    bool CanToggle, MediaProgress Progress)
{
    internal Color? Tint { get; init; }
    internal bool CanSeek { get; init; }
}

internal readonly record struct MediaProgress(TimeSpan Start, TimeSpan End, TimeSpan Position,
    DateTimeOffset Updated, double Rate)
{
    internal double Duration => Math.Max(0, End.TotalSeconds - Start.TotalSeconds);

    internal long? SeekTicks(double elapsed)
    {
        if (!double.IsFinite(elapsed) || End <= Start)
            return null;
        decimal ticks = Start.Ticks + (decimal)Math.Clamp(elapsed, 0, Duration) * TimeSpan.TicksPerSecond;
        return (long)Math.Clamp(ticks, Start.Ticks, End.Ticks);
    }

    internal double Elapsed(DateTimeOffset now)
    {
        var offset = Updated != default && double.IsFinite(Rate) ? Math.Max(0, (now - Updated).TotalSeconds) * Rate : 0;
        return Math.Clamp(Position.TotalSeconds - Start.TotalSeconds + offset, 0, Duration);
    }
}
