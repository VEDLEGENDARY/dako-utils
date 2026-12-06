using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.NotificationCenter;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed partial class DynamicIslandFeature
{
    private void ToggleCompactMusic()
    {
        if (mediaCommandPending || media is not { } track)
            return;
        heldCompactTrack = track;
        SendMedia("toggle");
    }

    private void SkipCompactTrack(bool forward) => SkipTrack(forward, direction => compactMusic?.ShowSkipFeedback(direction));

    private void SkipTrack(bool forward, Action<bool> feedback)
    {
        if (mediaCommandPending || media is not { } track || (forward ? !track.CanNext : !track.CanPrevious))
            return;
        feedback(forward);
        SendMedia(forward ? "next" : "previous");
    }
    private bool HandleExpandedMusicWheel(Point screen, int delta, long now)
    {
        if (delta == 0 || showingSections || embeddedFeature is not null || activeSection != IslandSection.Music ||
            expandedMusic is not { IsVisible: true } player || PresentationSource.FromVisual(player) is null)
            return false;

        var point = player.PointFromScreen(screen);
        if (!new Rect(player.RenderSize).Contains(point) || pageScroller is not { } viewport ||
            !new Rect(viewport.RenderSize).Contains(viewport.PointFromScreen(screen)))
            return false;

        for (var hit = VisualTreeHelper.HitTest(player, point)?.VisualHit; hit is not null && hit != player;
            hit = VisualTreeHelper.GetParent(hit))
        {
            if (hit is System.Windows.Controls.Primitives.ButtonBase or Slider)
                return false;
        }

        if (expandedTrackMotion.WheelDirection(delta, now) is { } forward)
            SkipTrack(forward, expandedTrackMotion.Play);
        return true;
    }

    private async Task RefreshMediaAsync(int revision)
    {
        var snapshot = await mediaBridge.ReadAsync(media?.Session, media?.Artwork, media?.Title, media?.Artist);
        if (revision != lifecycle || suppressed)
            return;
        if (media?.Session != snapshot?.Session || media?.Title != snapshot?.Title || media?.Artist != snapshot?.Artist)
        {
            mediaCommandFailed = false;
            heldCompactTrack = null;
        }
        media = snapshot;
        UpdateLyricsButton();
        RenderMusic();
        RenderActivity();
    }
    private IslandMusicPage MusicView()
    {
        var music = new IslandMusicPage
        {
            MaxWidth = 344,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            RenderTransform = expandedTrackMotion.Translation
        };
        expandedMusic = music;
        music.IsVisibleChanged += (_, _) =>
        {
            if (!music.IsVisible)
                expandedTrackMotion.Reset();
        };
        ObservePageSize(music);
        artwork = music.Artwork;
        artworkFallback = music.ArtworkFallback;
        mediaTitle = music.TitleText;
        artist = music.ArtistText;
        music.Progress.Seek += SeekTrack;
        musicControls = music.Transport;
        musicHint = music.Hint;
        lyricsButton = music.Lyrics;
        mediaPrevious = music.Previous;
        mediaToggle = music.PlayPause;
        mediaNext = music.Next;
        StyleTransport(mediaPrevious, "previous");
        StyleTransport(mediaToggle, "play");
        StyleTransport(mediaNext, "next");
        mediaPrevious.Click += (_, _) => SendMedia("previous");
        mediaToggle.Click += (_, _) => SendMedia("toggle");
        mediaNext.Click += (_, _) => SendMedia("next");
        lyricsButton.Click += (_, _) => OpenLyrics();
        UpdateLyricsButton();
        RenderMusic();
        return music;
    }

    private void OpenLyrics()
    {
        if (!readSettings().IslandLyricsEnabled || media is not { } track)
            return;
        lyricsWindow?.Close();
        lyricsWindow = UtilityUi.ShowDocument(Text("LyricsTitle"), 480, 540,
            window => LyricsLookup.View(window, track.Title, track.Artist), value => lyricsWindow = value);
    }

    private void UpdateLyricsButton()
    {
        if (lyricsButton is null) return;
        lyricsButton.Visibility = readSettings().IslandLyricsEnabled ? Visibility.Visible : Visibility.Collapsed;
        lyricsButton.IsEnabled = media is not null;
    }

    private static void StyleTransport(Button button, string action)
    {
        SetButtonLabel(button, button.Content?.ToString() ?? string.Empty);
        button.Style = OverlayHost.ShellStyle("MusicTransportButton");
        button.ClearValue(Control.BackgroundProperty);
        button.ClearValue(Control.BorderBrushProperty);
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(0);
        button.Width = button.Height = 44;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Content = MediaTransportIcon(action);
    }

    private static FrameworkElement MediaTransportIcon(string action) => IslandMusicCard.TransportIcon(action);

    private void RenderMusic()
    {
        if (!showingSections && activeSection == IslandSection.Controls && embeddedFeature is null)
            controlsMusic?.Render(media, mediaCommandPending, mediaCommandFailed);
        if (activeSection != IslandSection.Music || expandedMusic is null || mediaTitle is null || artist is null || artwork is null || mediaToggle is null)
            return;
        mediaTitle.Text = media?.Title ?? Text("IslandNoMedia");
        artist.Text = media?.Artist ?? string.Empty;
        artwork.Source = media?.Artwork;
        if (musicControls is not null)
            musicControls.Visibility = media is null ? Visibility.Collapsed : Visibility.Visible;
        if (musicHint is not null)
            musicHint.Visibility = media is null ? Visibility.Visible : Visibility.Collapsed;
        bool playing = media?.Playing == true;
        SetButtonLabel(mediaToggle, Text(playing ? "IslandPause" : "IslandPlay"));
        if (mediaToggle.Tag is not bool lastPlaying || lastPlaying != playing)
        {
            mediaToggle.Content = MediaTransportIcon(playing ? "pause" : "play");
            mediaToggle.Tag = playing;
        }
        if (artworkFallback is not null)
            artworkFallback.Visibility = artwork.Source is null ? Visibility.Visible : Visibility.Collapsed;
        mediaToggle.IsEnabled = media is { CanToggle: true } || (media?.Playing == true ? media.CanPause : media?.CanPlay == true);
        if (mediaPrevious is not null)
            mediaPrevious.IsEnabled = media?.CanPrevious == true;
        if (mediaNext is not null)
            mediaNext.IsEnabled = media?.CanNext == true;
        expandedMusic.Progress.Update(media, mediaCommandPending);
    }

    private void SeekTrack(MediaSnapshot target, long ticks)
    {
        if (media is { CanSeek: true } current && current.Session == target.Session && current.Title == target.Title &&
            current.Artist == target.Artist)
            SendMedia("seek", ticks);
    }

    private async void SendMedia(string action, long? position = null)
    {
        if (mediaCommandPending || media is not { Session: var session } current)
            return;
        var revision = lifecycle;
        mediaCommandPending = true;
        mediaCommandFailed = false;
        RenderMusic();
        void SetFailure(bool failed)
        {
            if (revision == lifecycle && media is { } shown && shown.Session == current.Session &&
                shown.Title == current.Title && shown.Artist == current.Artist)
                mediaCommandFailed = failed;
        }
        try
        {
            try
            {
                var accepted = action switch
                {
                    "seek" => current.CanSeek && position is { } ticks && await session.TryChangePlaybackPositionAsync(ticks),
                    "previous" => current.CanPrevious && await session.TrySkipPreviousAsync(),
                    "next" => current.CanNext && await session.TrySkipNextAsync(),
                    _ when current.CanToggle => await session.TryTogglePlayPauseAsync(),
                    _ when current.Playing => current.CanPause && await session.TryPauseAsync(),
                    _ => current.CanPlay && await session.TryPlayAsync()
                };
                SetFailure(!accepted);
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException)
            {
                SettingsStore.Log(error);
                SetFailure(true);
            }
            if (mediaRead is { IsCompleted: false } pending)
            {
                try { await pending; }
                catch (Exception error) { SettingsStore.Log(error); }
            }
            if (revision == lifecycle && window is not null)
                await (mediaRead = RefreshMediaAsync(revision));
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            SetFailure(true);
        }
        finally
        {
            if (revision == lifecycle)
            {
                mediaCommandPending = false;
                RenderMusic();
            }
        }
    }
}
