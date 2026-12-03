using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class RollingText : Grid
{
    private readonly List<Cell> cells = [];
    private readonly Dictionary<char, string> glyphCache = new();
    private readonly Func<bool>? motion;
    private double fontSize;
    private double lineHeight;
    private readonly FontWeight weight;
    private Brush foreground;
    private readonly bool announceChanges;
    internal string Text { get; private set; } = string.Empty;

    internal Brush Ink
    {
        set
        {
            if (ReferenceEquals(foreground, value)) return;
            foreground = value;
            foreach (var cell in cells) cell.Current.Foreground = cell.Departing.Foreground = value;
        }
    }

    internal RollingText(Func<bool>? motion = null, double fontSize = 11, double lineHeight = 13,
        FontWeight? weight = null, Brush? foreground = null, bool announceChanges = true)
    {
        this.motion = motion;
        this.announceChanges = announceChanges;
        this.fontSize = fontSize;
        this.lineHeight = lineHeight;
        this.weight = weight ?? FontWeights.SemiBold;
        this.foreground = foreground ?? Dako.ThemeInk.Primary;
        Height = lineHeight;
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
        if (announceChanges) AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
    }

    internal void Update(string text, bool countsDown, int staticSuffixLength = 0)
    {
        if (Text == text) return;
        bool sameLength = Text.Length == text.Length;
        bool animate = sameLength && ((IsLoaded && IsVisible) || MotionClock.IsDeterministic) && (motion?.Invoke() ?? true) &&
            Theme.Environment.Motion != MotionLevel.Off && !Theme.Environment.ContrastActive;
        Text = text;

        // Each grapheme gets one cell. The common case of ASCII or localized BMP
        // digits uses cached strings and the same visuals and transforms every tick.
        int index = 0;
        for (int offset = 0; offset < text.Length; index++)
        {
            int length = StringInfo.GetNextTextElementLength(text.AsSpan(offset));
            var glyph = length == 1 ? Glyph(text[offset]) : text.Substring(offset, length);
            if (index == cells.Count) AddCell();
            var cell = cells[index];
            var previous = cell.Current.Text;
            if (glyph != previous)
            {
                cell.Change(glyph, previous, animate && offset < text.Length - staticSuffixLength &&
                    IsDigit(glyph) && IsDigit(previous), countsDown ? 1 : -1);
            }
            offset += length;
        }
        for (int i = index; i < cells.Count; i++)
        {
            cells[i].Motion.SnapTo(1);
            cells[i].Window.Visibility = Visibility.Collapsed;
        }
        for (int i = 0; i < index; i++) cells[i].Window.Visibility = Visibility.Visible;

        if (announceChanges && IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private string Glyph(char value)
    {
        if (!glyphCache.TryGetValue(value, out var glyph)) glyphCache[value] = glyph = value.ToString();
        return glyph;
    }

    private static bool IsDigit(string glyph) => glyph.Length != 0 &&
        CharUnicodeInfo.GetUnicodeCategory(glyph, 0) == UnicodeCategory.DecimalDigitNumber;

    private void AddCell()
    {
        var cell = new Cell(this);
        Grid.SetColumn(cell.Window, cells.Count);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Children.Add(cell.Window);
        cells.Add(cell);
    }

    private TextBlock CreateGlyph(TranslateTransform transform)
    {
        var text = new TextBlock { FontSize = fontSize, FontWeight = weight, Foreground = foreground,
            LineHeight = lineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, RenderTransform = transform };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    internal void SetSize(double font, double line)
    {
        if (fontSize == font && lineHeight == line) return;
        Stop();
        fontSize = font;
        Height = lineHeight = line;
        foreach (var cell in cells)
        {
            cell.Window.Height = line;
            cell.Current.FontSize = cell.Departing.FontSize = font;
            cell.Current.LineHeight = cell.Departing.LineHeight = line;
        }
    }

    internal void Stop() { foreach (var cell in cells) cell.Motion.SnapTo(1); }
    internal void RefreshMotionPreference() { if (!(motion?.Invoke() ?? true)) Stop(); }

    protected override AutomationPeer OnCreateAutomationPeer() => new RollingPeer(this);

    private sealed class RollingPeer(RollingText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => owner.Text;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }

    private sealed class Cell
    {
        private readonly RollingText owner;
        private readonly TranslateTransform incoming = new();
        private readonly TranslateTransform outgoing = new();
        private double travel;
        internal Grid Window { get; }
        internal TextBlock Current { get; }
        internal TextBlock Departing { get; }
        internal SpringDriver Motion { get; }

        internal Cell(RollingText owner)
        {
            this.owner = owner;
            Window = new Grid { Height = owner.lineHeight, ClipToBounds = true };
            Current = owner.CreateGlyph(incoming);
            Departing = owner.CreateGlyph(outgoing);
            Departing.Opacity = 0;
            Window.Children.Add(Departing);
            Window.Children.Add(Current);
            Motion = new SpringDriver(1, Tokens.Glide, Draw, .005, calmFade: true);
        }

        internal void Change(string value, string old, bool animate, int direction)
        {
            Current.Text = value;
            if (!animate) { Motion.SnapTo(1); return; }
            Departing.Text = old;
            travel = Theme.Environment.Motion == MotionLevel.Full ? direction * owner.lineHeight : 0;
            Motion.SnapTo(0);
            Motion.To(1);
        }

        private void Draw(double value)
        {
            double alpha = Math.Clamp(value, 0, 1);
            incoming.Y = travel * (1 - value);
            outgoing.Y = -travel * value;
            Current.Opacity = alpha;
            Departing.Opacity = 1 - alpha;
            if (value == 1) Departing.Text = string.Empty;
        }
    }
}
