using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandRollingDigits : Grid
{
    private sealed record Cell(Grid Window, TextBlock Current, TextBlock Departing,
        TranslateTransform Incoming, TranslateTransform Outgoing);
    private readonly List<Cell> cells = new();
    private readonly Func<bool> motion;
    private readonly double fontSize, lineHeight, seconds;
    private readonly FontWeight weight;
    private Brush foreground;
    private string[] previous = [];
    private bool connected;
    internal string Text { get; private set; } = string.Empty;
    internal Brush Ink
    {
        set
        {
            if (foreground == value) return;
            foreground = value;
            foreach (var cell in cells)
                cell.Current.Foreground = cell.Departing.Foreground = value;
        }
    }

    internal IslandRollingDigits(Func<bool>? motion = null, double fontSize = 11, double lineHeight = 13,
        double seconds = .3, FontWeight? weight = null, Brush? foreground = null)
    {
        this.motion = motion ?? (() => SystemParameters.ClientAreaAnimation);
        this.fontSize = fontSize; this.lineHeight = lineHeight; this.seconds = seconds;
        this.weight = weight ?? FontWeights.SemiBold;
        this.foreground = foreground ?? Brushes.White;
        Height = lineHeight;
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        Loaded += (_, _) =>
        {
            if (connected) return;
            connected = true;
            SystemParameters.StaticPropertyChanged += PreferenceChanged;
        };
        Unloaded += (_, _) =>
        {
            if (connected) SystemParameters.StaticPropertyChanged -= PreferenceChanged;
            connected = false;
            Stop();
        };
    }

    internal void Update(string text, bool countsDown, int staticSuffixLength = 0)
    {
        if (Text == text) return;
        Text = text;
        var glyphs = new List<string>();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) glyphs.Add(enumerator.GetTextElement());
        bool sameLength = cells.Count == glyphs.Count;
        if (!sameLength)
        {
            Stop();
            cells.Clear();
            Children.Clear();
            ColumnDefinitions.Clear();
            for (int index = 0; index < glyphs.Count; index++)
            {
                var slot = new Grid { Height = lineHeight, ClipToBounds = true };
                var incoming = new TranslateTransform();
                var outgoing = new TranslateTransform();
                var current = Glyph(incoming);
                var departing = Glyph(outgoing);
                departing.Opacity = 0;
                slot.Children.Add(departing);
                slot.Children.Add(current);
                Grid.SetColumn(slot, index);
                ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Children.Add(slot);
                cells.Add(new(slot, current, departing, incoming, outgoing));
            }
        }
        bool animate = sameLength && IsLoaded && IsVisible && motion();
        for (int index = 0; index < glyphs.Count; index++)
        {
            var cell = cells[index];
            var glyph = glyphs[index];
            if (sameLength && previous[index] == glyph) continue;
            Clear(cell);
            cell.Current.Text = glyph;
            // Measure a full tabular digit even while its departing neighbor fades.
            cell.Current.Measure(new Size(double.PositiveInfinity, lineHeight));
            cell.Window.Width = cell.Current.DesiredSize.Width;
            if (!animate || index >= glyphs.Count - staticSuffixLength || !IsDigit(glyph) || !IsDigit(previous[index])) continue;
            cell.Departing.Text = previous[index];
            cell.Departing.Opacity = 0;
            double direction = countsDown ? 1 : -1;
            Animate(cell.Incoming, TranslateTransform.YProperty, -direction * lineHeight, 0);
            Animate(cell.Outgoing, TranslateTransform.YProperty, 0, direction * lineHeight);
            Animate(cell.Current, UIElement.OpacityProperty, 0, 1);
            Animate(cell.Departing, UIElement.OpacityProperty, 1, 0);
        }
        previous = glyphs.ToArray();
    }

    private static bool IsDigit(string glyph) => CharUnicodeInfo.GetUnicodeCategory(glyph, 0) == UnicodeCategory.DecimalDigitNumber;
    private TextBlock Glyph(TranslateTransform transform)
    {
        var text = new TextBlock { FontSize = fontSize, FontWeight = weight, Foreground = foreground,
            LineHeight = lineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, RenderTransform = transform };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    private void Animate(Animatable target, DependencyProperty property, double from, double to) =>
        target.BeginAnimation(property, IslandTiming.Smooth(from, to, seconds));
    private void Animate(UIElement target, DependencyProperty property, double from, double to) =>
        target.BeginAnimation(property, IslandTiming.Smooth(from, to, seconds));

    private static void Clear(Cell cell)
    {
        cell.Incoming.BeginAnimation(TranslateTransform.YProperty, null);
        cell.Outgoing.BeginAnimation(TranslateTransform.YProperty, null);
        cell.Current.BeginAnimation(UIElement.OpacityProperty, null);
        cell.Departing.BeginAnimation(UIElement.OpacityProperty, null);
        cell.Incoming.Y = cell.Outgoing.Y = 0;
        cell.Current.Opacity = 1;
        cell.Departing.Opacity = 0;
    }

    internal void Stop() { foreach (var cell in cells) Clear(cell); }
    internal void RefreshMotionPreference() { if (!motion()) Stop(); }
    private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(() => { if (connected) RefreshMotionPreference(); });
    }
}
