using System;
using System.Collections.Generic;
using Dako.Controls;
using Dako.Icons;
using Dako.Motion;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCompactAgent : Button
{
    internal const double MinimumRoom = 44;
    private const double GlyphSize = 14;
    private readonly RollingText reading = new(fontSize: 15, lineHeight: 18, weight: FontWeights.Medium, announceChanges: false);
    private readonly StackPanel orbs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Dictionary<string, Orb> active = new(StringComparer.Ordinal);
    private readonly double readingInset;
    private readonly double markWidth;
    private (int Length, string Culture, double Dpi)? measured;
    private double preferredWidth;
    private const double CameraPadding = 6;

    internal IslandCompactAgent(double cameraWidth, double height, Func<double, double, double> inset, Action open)
    {
        Height = height;
        Visibility = Visibility.Collapsed;
        Style = OverlayHost.ShellStyle("IslandDownloadFileButton");
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cameraWidth) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        markWidth = inset(GlyphSize + 4, (GlyphSize + 4) / 2) + GlyphSize;
        orbs.Margin = new Thickness(markWidth - GlyphSize, 0, 0, 0);
        orbs.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(orbs);
        readingInset = inset(15 * .72, 0);
        var fit = new Viewbox { Child = reading, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(CameraPadding, 0, readingInset, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(fit, 2);
        body.Children.Add(fit);
        Content = body;
        Click += (_, _) => open();
        AutomationProperties.SetName(this, Text("IslandAgents"));
    }

    internal static Path CreateMark(Func<double, double, double> inset) => new()
    {
        Width = GlyphSize, Height = GlyphSize, Stretch = Stretch.Uniform, Stroke = Dako.ThemeInk.Island,
        StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round, Data = Dako.Icons.IconRegistry.TerminalMark,
        Margin = new Thickness(inset(GlyphSize + 4, (GlyphSize + 4) / 2), 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
    };

    internal double Update(IslandAgentTurn oldest, DateTime now, IReadOnlyList<IslandAgentTurn>? turns = null, bool complete = false)
    {
        string value = Clock(now.ToUniversalTime() - oldest.StartedUtc);
        reading.Update(value, countsDown: false);
        ShowOrbs(turns ?? [oldest], complete ? oldest.Provider : null);
        string provider = DisplayName(oldest.Provider) ?? Text("IslandAgents");
        AutomationProperties.SetItemStatus(this, provider + ", " + value);
        ToolTip = provider + ", " + value;
        var culture = CultureInfo.CurrentUICulture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var layout = (value.Length, culture.Name, dpi);
        if (measured == layout) return preferredWidth;
        measured = layout;
        string sample = string.Concat(value.Select(character => char.IsDigit(character) ? '0' : character));
        var face = new Typeface(FontFamily, FontStyle, FontWeights.Medium, FontStretch);
        double width = new FormattedText(sample, culture, FlowDirection, face, 15,
            Dako.ThemeInk.Island, dpi).WidthIncludingTrailingWhitespace;
        preferredWidth = Math.Clamp(Math.Ceiling(Math.Max(width + readingInset, markWidth + Math.Max(0, active.Count - 1) * 15) + CameraPadding), MinimumRoom, 80);
        return preferredWidth;
    }

    private void ShowOrbs(IReadOnlyList<IslandAgentTurn> turns, string? completed)
    {
        var providers = turns.Select(turn => DisplayName(turn.Provider)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var provider in active.Keys.Where(provider => !providers.Contains(provider)).ToArray())
        {
            orbs.Children.Remove(active[provider]);
            active.Remove(provider);
        }
        foreach (var turn in turns)
        {
            if (DisplayName(turn.Provider) is not { } provider) continue;
            if (!active.TryGetValue(provider, out var orb))
            {
                orb = new Orb(provider);
                active.Add(provider, orb);
                orbs.Children.Add(orb);
                measured = null;
            }
            orb.Update(turn.LastActivityUtc, completed == turn.Provider);
        }
    }

    private static string? DisplayName(string provider) => provider switch
    {
        "Codex" => "Codex", "Claude" => "Claude", "OpenCode" => "OpenCode", "GitHub Copilot" => "GitHub Copilot", _ => null
    };

    private sealed class Orb : Border
    {
        private readonly IconMorph glyph = new() { Width = 13, Height = 13, Symbol = Icon.Location };
        private readonly ScaleTransform pulse = new();
        private DateTime last;
        private bool complete;
        private bool breathing;

        internal Orb(string name)
        {
            Width = Height = 15;
            ToolTip = name;
            AutomationProperties.SetName(this, name);
            SetResourceReference(CornerRadiusProperty, "Radius.Pill");
            SetResourceReference(BackgroundProperty, "Fill.Control");
            glyph.SetResourceReference(IconMorph.InkProperty, "Island.Label");
            Child = glyph;
            RenderTransformOrigin = new Point(.5, .5);
            RenderTransform = pulse;
            Loaded += (_, _) => { Theme.Environment.Changed += Refresh; Refresh(); };
            Unloaded += (_, _) => { Theme.Environment.Changed -= Refresh; Stop(); };
            IsVisibleChanged += (_, _) => Refresh();
        }

        internal void Update(DateTime changed, bool finished)
        {
            bool burst = last != default && last != changed;
            last = changed;
            bool changedState = complete != finished;
            complete = finished;
            glyph.Symbol = complete ? Icon.Check : Icon.Location;
            if (changedState) Refresh();
            if (burst && IsVisible && IsLoaded && Theme.Environment.Motion == MotionLevel.Full &&
                !Theme.Environment.ContrastActive)
            {
                var pop = SpringAnimation.Bake(Tokens.Tap, 1.28, 1);
                MotionEffects.Apply(pulse, ScaleTransform.ScaleXProperty, pop);
                MotionEffects.Apply(pulse, ScaleTransform.ScaleYProperty, pop);
            }
        }

        private void Refresh()
        {
            bool run = !complete && IsLoaded && IsVisible && Theme.Environment.Motion == MotionLevel.Full &&
                !Theme.Environment.ContrastActive;
            if (run == breathing) return;
            breathing = run;
            MotionEffects.Breathe(glyph, breathing);
        }

        private void Stop()
        {
            breathing = false;
            MotionEffects.Breathe(glyph, false);
            MotionEffects.Apply(pulse, ScaleTransform.ScaleXProperty, null);
            MotionEffects.Apply(pulse, ScaleTransform.ScaleYProperty, null);
        }
    }

    internal static string Clock(TimeSpan elapsed)
    {
        long seconds = (long)Math.Max(0, elapsed.TotalSeconds);
        return seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
    }
}
