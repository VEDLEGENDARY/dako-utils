using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Dako;

internal class IslandReadingTile : Button
{
    private readonly TextBlock plain;
    private readonly StackPanel labels;
    private readonly TextBlock value;
    private readonly TextBlock caption;
    private readonly Border circle;
    private readonly Dako.Motion.ColorSpring fill;
    private readonly Dako.Controls.RollingText rolling = new();
    private readonly Viewbox readingHost;
    private (string Symbol, bool Active)? appearance;
    internal string Reading { get; private set; } = string.Empty;

    internal IslandReadingTile(string symbol, string title, Action action)
    {
        IslandControlTile.Configure(this, symbol, title, action);
        var content = (StackPanel)Content;
        circle = (Border)content.Children[0];
        fill = new Dako.Motion.ColorSpring(this, Color.FromArgb(19, 255, 255, 255));
        circle.Background = fill.Brush;
        plain = (TextBlock)content.Children[1];
        labels = new StackPanel { Height = 28, Width = 68, Margin = new Thickness(0, 6, 0, 0) };
        value = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Dako.ThemeInk.Island,
            MaxWidth = 68 / .7, TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        caption = new TextBlock { FontSize = 11, FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Color.FromArgb(179, 255, 255, 255)),
            MaxWidth = 68 / .85, TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        readingHost = new Viewbox { Height = 13, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = value };
        labels.Children.Add(readingHost);
        labels.Children.Add(new Viewbox { Height = 13, Margin = new Thickness(0, 1, 0, 0),
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = caption });
    }

    internal void Render(string symbol, string title, string? reading = null, bool active = false, string? compactTitle = null,
        bool? countsDown = null)
    {
        if (appearance != (symbol, active))
        {
            fill.Retarget(active ? Color.FromRgb(255, 159, 10) : Color.FromArgb(19, 255, 255, 255));
            circle.Child = IslandControlTile.Icon(symbol, active ? Dako.ThemeInk.Selected : new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)));
            appearance = (symbol, active);
        }
        var old = Reading;
        Reading = reading ?? string.Empty;
        var content = (StackPanel)Content;
        var desired = reading is null ? (UIElement)plain : labels;
        if (content.Children[1] != desired)
        {
            content.Children.RemoveAt(1);
            content.Children.Add(desired);
        }
        plain.Text = title;
        value.Text = Reading;
        if (countsDown is { } down && reading is not null)
        {
            if (readingHost.Child != rolling) readingHost.Child = rolling;
            rolling.Update(Reading, down);
        }
        else
        {
            rolling.Stop();
            if (readingHost.Child != value) readingHost.Child = value;
        }
        var typeface = new Typeface(caption.FontFamily, caption.FontStyle, caption.FontWeight, caption.FontStretch);
        var measured = new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface,
            11, Dako.ThemeInk.Island, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
        caption.Text = compactTitle is not null && measured > 68 / .85 ? compactTitle : title;
        AutomationProperties.SetName(this, title);
        ToolTip = title + (reading is null ? string.Empty : " · " + reading);
        if (old != Reading && UIElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, Reading);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ReadingPeer(this);
    private sealed class ReadingPeer(IslandReadingTile owner) : ButtonAutomationPeer(owner), IValueProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Value
            ? this : base.GetPattern(patternInterface);
        public bool IsReadOnly => true;
        public string Value => owner.Reading;
        public void SetValue(string value) => throw new InvalidOperationException("This reading is read-only.");
    }
}
