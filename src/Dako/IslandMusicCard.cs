using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandMusicCard : Border
{
    private readonly Image artwork = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock title;
    private readonly TextBlock artist;
    private readonly Button titles;
    private readonly StackPanel transport;
    private readonly Button previous;
    private readonly Button toggle;
    private readonly Button next;
    private bool? shownPlaying;
    private readonly Dako.Controls.MusicProgress progress = new();
    private readonly Dako.Material.ArtworkGlow glow = new();

    internal IslandMusicCard(Action openMusic, Action<string> command, Action<MediaSnapshot, long>? seek = null)
    {
        MinHeight = 80;
        CornerRadius = new CornerRadius(18);
        Background = Dako.ThemeInk.Brush("Island.Wash.Subtle");
        var row = new Grid { Margin = new Thickness(12, 0, 12, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var coverLayers = new Grid { Width = 56, Height = 56, Background = Dako.ThemeInk.Plate,
            Clip = new RectangleGeometry(new Rect(0, 0, 56, 56), 10.64, 10.64) };
        var note = new System.Windows.Shapes.Path { Data = Dako.Icons.IconRegistry.ArtworkNoteMark,
            Fill = Dako.ThemeInk.Brush("Island.LabelSecondary"), Width = 17, Height = 17,
            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        coverLayers.Children.Add(note);
        coverLayers.Children.Add(artwork);
        coverLayers.Children.Add(new Border { BorderThickness = new Thickness(.5), CornerRadius = new CornerRadius(10.64),
            BorderBrush = Dako.ThemeInk.Brush("Island.Wash.Active"), IsHitTestVisible = false });
        var cover = new Button { Content = coverLayers, Width = 56, Height = 56,
            Style = OverlayHost.ShellStyle("IslandMusicCoverButton"), VerticalAlignment = VerticalAlignment.Center };
        cover.Click += (_, _) => openMusic();
        SetLabel(cover, Text("IslandNowPlaying"));
        glow.Margin = new Thickness(-16, 0, -16, 0);
        row.Children.Add(glow);
        row.Children.Add(cover);
        title = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Dako.ThemeInk.Island,
            TextTrimming = TextTrimming.CharacterEllipsis };
        artist = new TextBlock { FontSize = 11, Foreground = Dako.ThemeInk.Brush("Island.LabelSecondary"),
            Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(title);
        labels.Children.Add(artist);
        titles = new Button { Content = labels, Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Style = OverlayHost.ShellStyle("IslandMusicTitleButton") };
        titles.Click += (_, _) => openMusic();
        SetColumn(titles, 1);
        row.Children.Add(titles);
        transport = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0), Height = 36 };
        Button Transport(string action, string label)
        {
            var button = new Button { Width = 36, Height = 36, Content = TransportIcon(action, compact: true),
                Style = OverlayHost.ShellStyle("IslandCompactTransportButton") };
            SetLabel(button, Text(label));
            button.Click += (_, _) => command(action);
            return button;
        }
        previous = Transport("previous", "IslandPreviousTrack");
        toggle = Transport("toggle", "IslandPlay");
        next = Transport("next", "IslandNextTrack");
        transport.Children.Add(previous);
        transport.Children.Add(toggle);
        transport.Children.Add(next);
        SetColumn(transport, 2);
        row.Children.Add(transport);
        row.Height = 72;
        var layout = new StackPanel();
        layout.Children.Add(row);
        progress.Margin = new Thickness(12, 0, 12, 8);
        if (seek is not null) progress.Seek += seek;
        layout.Children.Add(progress);
        Child = layout;
        Render(null);
    }

    internal void Render(MediaSnapshot? snapshot, bool pending = false, bool failed = false)
    {
        title.Text = snapshot?.Title ?? Text("IslandNoMedia");
        artist.Text = failed ? Text("IslandPlaybackFailed") : snapshot?.Artist ?? Text("IslandMusicHint");
        artist.Foreground = failed ? Dako.ThemeInk.Warning : Dako.ThemeInk.Brush("Island.LabelSecondary");
        SetLabel(titles, title.Text + (artist.Text.Length > 0 ? " · " + artist.Text : string.Empty));
        if (!ReferenceEquals(artwork.Source, snapshot?.Artwork))
        {
            artwork.Source = snapshot?.Artwork;
            Motion.MotionEffects.Enter(artwork);
        }
        progress.Update(snapshot, pending);
        glow.SetTint(snapshot?.Artwork is null ? null : snapshot.Tint);
        transport.Visibility = snapshot is null ? Visibility.Collapsed : Visibility.Visible;
        previous.Visibility = snapshot?.CanPrevious == true ? Visibility.Visible : Visibility.Collapsed;
        next.Visibility = snapshot?.CanNext == true ? Visibility.Visible : Visibility.Collapsed;
        previous.Margin = new Thickness(0, 0, 12, 0);
        next.Margin = new Thickness(12, 0, 0, 0);
        previous.IsEnabled = next.IsEnabled = !pending;
        toggle.IsEnabled = !pending && (snapshot?.CanToggle == true ||
            (snapshot?.Playing == true ? snapshot.CanPause : snapshot?.CanPlay == true));
        var playing = snapshot?.Playing == true;
        if (shownPlaying != playing)
        {
            toggle.Content = TransportIcon(playing ? "pause" : "play", compact: true);
            shownPlaying = playing;
        }
        SetLabel(toggle, Text(playing ? "IslandPause" : "IslandPlay"));
    }

    private static void SetLabel(Button button, string text)
    {
        AutomationProperties.SetName(button, text);
        button.ToolTip = text;
    }

    internal static FrameworkElement TransportIcon(string action, bool compact = false)
    {
        Geometry path = action switch
        {
            "pause" => Dako.Icons.IconRegistry.TransportPause,
            "previous" => Dako.Icons.IconRegistry.TransportBack,
            "next" => Dako.Icons.IconRegistry.TransportNext,
            _ => Dako.Icons.IconRegistry.TransportPlay
        };
        var size = action is "play" or "pause" or "toggle" ? (compact ? 22 : 28) : (compact ? 16 : 19);
        return new System.Windows.Shapes.Path { Data = path, Fill = Dako.ThemeInk.Island,
            Stretch = Stretch.Uniform, Width = size, Height = size, IsHitTestVisible = false };
    }

    private static void SetColumn(UIElement element, int column) => Grid.SetColumn(element, column);
}
