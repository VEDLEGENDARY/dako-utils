using System;
using System.Windows;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Icons;

public sealed class IconMorph : FrameworkElement
{
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(Icon),
        typeof(IconMorph), new FrameworkPropertyMetadata(Icon.Search, SymbolChanged));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(IconMorph),
        new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly SpringDriver progress;
    private readonly PathGeometry speaker = new();
    private readonly PathFigure wave1 = new() { Segments = [new QuadraticBezierSegment()] };
    private readonly PathFigure wave2 = new() { Segments = [new QuadraticBezierSegment()] };
    private readonly SpringDriver muteMorph;
    private Icon from = Icon.Search;
    private bool interpolateSound;
    private IconContourMotion? morph;
    private (Icon First, Icon Second)? morphPair;

    public IconMorph()
    {
        progress = new SpringDriver(1, Tokens.Glide, _ => InvalidateVisual(), .005, calmFade: true);
        muteMorph = new SpringDriver(0, Tokens.Glide, _ => InvalidateVisual(), .003);
        speaker.Figures.Add(wave1);
        speaker.Figures.Add(wave2);
        Unloaded += (_, _) => Finish();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Finish(); };
    }

    public Icon Symbol { get => (Icon)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    private static void SymbolChanged(DependencyObject element, DependencyPropertyChangedEventArgs e) =>
        ((IconMorph)element).Change((Icon)e.OldValue, (Icon)e.NewValue);

    private void Change(Icon previous, Icon next)
    {
        from = previous;
        interpolateSound = IsSound(previous) && IsSound(next) && Theme.Environment.Motion == MotionLevel.Full;
        var pair = Theme.Environment.Motion == MotionLevel.Full ? IconContourMotion.Pair(previous, next) : null;
        if (pair != morphPair)
        {
            morphPair = pair;
            morph = pair is { } value ? new IconContourMotion(value.First, value.Second) : null;
            if (pair is { } initialized) muteMorph.SnapTo(previous == initialized.First ? 0 : 1);
        }
        if (!IsLoaded || !IsVisible || Theme.Environment.ContrastActive || Theme.Environment.Motion == MotionLevel.Off)
        {
            Finish();
            return;
        }
        if (interpolateSound)
        {
            progress.SnapTo(1);
            muteMorph.To(next == Icon.Mute ? 1 : 0);
        }
        else if (morphPair is { } active)
        {
            progress.SnapTo(1);
            muteMorph.To(next == active.Second ? 1 : 0);
        }
        else
        {
            muteMorph.SnapTo(next == Icon.Mute ? 1 : 0);
            progress.SnapTo(0);
            progress.To(1);
        }
    }

    private static bool IsSound(Icon icon) => icon is Icon.Sound or Icon.Mute;

    private void Finish()
    {
        muteMorph.SnapTo(Symbol == Icon.Mute || (morphPair is { } pair && Symbol == pair.Second) ? 1 : 0);
        progress.SnapTo(1);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Min(24, availableSize.Width), Math.Min(24, availableSize.Height));

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0 || Ink is null) return;
        double size = Math.Min(ActualWidth, ActualHeight);
        dc.PushTransform(new TranslateTransform((ActualWidth - size) / 2, (ActualHeight - size) / 2));
        dc.PushTransform(new ScaleTransform(size / 24, size / 24));
        var pen = new Pen(Ink, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (interpolateSound && Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
        {
            double t = Math.Clamp(muteMorph.Value, 0, 1);
            SetWave(wave1, new Point(16, 9 + t), new Point(19 - .5 * t, 12 + .5 * t), new Point(16 + 5 * t, 15));
            SetWave(wave2, new Point(19 + 2 * t, 6 + 4 * t), new Point(25 - 6.5 * t, 12 + .5 * t), new Point(19 - 3 * t, 18 - 3 * t));
            dc.DrawGeometry(null, pen, IconRegistry.SpeakerBody);
            dc.DrawGeometry(null, pen, speaker);
        }
        else if (morph is not null && morphPair is { } pair &&
            Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
        {
            double t = muteMorph.Value;
            var shape = t <= .005 ? IconRegistry.Get(pair.First) :
                t >= .995 ? IconRegistry.Get(pair.Second) : morph.At(t);
            dc.DrawGeometry(null, pen, shape);
        }
        else
        {
            double t = Math.Clamp(progress.Value, 0, 1);
            bool scale = Theme.Environment.Motion == MotionLevel.Full;
            Draw(from, 1 - t, scale ? 1 - .12 * t : 1);
            Draw(Symbol, t, scale ? .88 + .12 * t : 1);
        }
        dc.Pop();
        dc.Pop();

        void Draw(Icon icon, double opacity, double scale)
        {
            if (opacity <= 0) return;
            dc.PushOpacity(opacity);
            if (scale != 1) dc.PushTransform(new ScaleTransform(scale, scale, 12, 12));
            dc.DrawGeometry(null, pen, IconRegistry.Get(icon));
            if (scale != 1) dc.Pop();
            dc.Pop();
        }
    }

    private static void SetWave(PathFigure figure, Point start, Point control, Point end)
    {
        figure.StartPoint = start;
        var curve = (QuadraticBezierSegment)figure.Segments[0];
        curve.Point1 = control;
        curve.Point2 = end;
    }
}
