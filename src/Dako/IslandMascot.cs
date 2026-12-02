using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Dako.Core;
using Dako.Motion;

namespace Dako;

internal sealed class IslandMascot : Button
{
    private readonly ScaleTransform character = new(1, 1);
    private readonly ScaleTransform eyelids = new(1, 1);
    private readonly TranslateTransform gaze = new();
    private readonly Path mouth;
    private readonly Grid stage;
    private MascotState state;
    private IDisposable? blink;
    private IDisposable? idle;
    private IDisposable? finish;

    internal IslandMascot()
    {
        Width = Height = 32;
        var name = ShellStrings.Text("IslandMascotTitle");
        AutomationProperties.SetName(this, name);
        ToolTip = name;
        SetResourceReference(StyleProperty, "Surface.Action");
        stage = new Grid { Width = 25, Height = 25, RenderTransform = character, RenderTransformOrigin = new Point(.5, .65) };
        var canvas = new Canvas { ClipToBounds = false };
        stage.Children.Add(canvas);

        // Kite-shaped paper lantern with two folds and a small hanging tassel.
        Add(canvas, "Accent", Geometry(new Point(12.5, 1), new Point(23, 8), new Point(20, 19),
            new Point(12.5, 23), new Point(4, 19), new Point(2, 8)), filled: true);
        Add(canvas, "Label.Primary", Geometry(new Point(4, 9), new Point(12.5, 4), new Point(21, 9)), filled: false);
        Add(canvas, "Accent", Geometry(new Point(12.5, 22), new Point(12.5, 25)), filled: false);
        var eyes = new Canvas { Width = 14, Height = 6, RenderTransform = gaze };
        Canvas.SetLeft(eyes, 6);
        Canvas.SetTop(eyes, 10);
        canvas.Children.Add(eyes);
        var eyeShapes = new Canvas { Width = 14, Height = 6, RenderTransform = eyelids, RenderTransformOrigin = new Point(.5, .5) };
        eyes.Children.Add(eyeShapes);
        foreach (int x in new[] { 2, 9 })
        {
            var eye = new Ellipse { Width = 2.6, Height = 4.5 };
            eye.SetResourceReference(Shape.FillProperty, "Accent.Text");
            Canvas.SetLeft(eye, x);
            eyeShapes.Children.Add(eye);
        }
        mouth = Add(canvas, "Accent.Text", Geometry(new Point(10, 17), new Point(14, 17)), filled: false);
        Content = stage;
        Click += (_, _) => React(MascotCue.Celebrate);
        Loaded += (_, _) => { Theme.Environment.Changed += RefreshMode; RefreshMode(); };
        Unloaded += (_, _) => { Theme.Environment.Changed -= RefreshMode; Stop(); };
        IsVisibleChanged += (_, _) => RefreshMode();
    }

    internal void Look(MouseEventArgs e)
    {
        if (!IsVisible) return;
        var point = e.GetPosition(stage);
        gaze.X = Theme.Environment.Motion == MotionLevel.Full ? Math.Clamp((point.X - 12) / 25, -2.2, 2.2) : 0;
        gaze.Y = Theme.Environment.Motion == MotionLevel.Full ? Math.Clamp((point.Y - 12) / 22, -1.2, 1.2) : 0;
        if (state.Mood is MascotMood.Idle or MascotMood.Sleepy) React(MascotCue.Look);
    }

    internal void React(MascotCue cue)
    {
        if (!IsLoaded || !IsVisible) return;
        var next = state.Update(cue);
        if (cue == MascotCue.Leave) gaze.X = gaze.Y = 0;
        if (next == state) return;
        state = next;
        UpdateFace();

        finish?.Dispose();
        finish = next.Mood is MascotMood.Blink or MascotMood.Surprised or MascotMood.Celebrate
            ? UiScheduler.Current.After(Dispatcher,
                next.Mood == MascotMood.Blink ? Tokens.SmallFade.TimeSpan : Tokens.PanelFade.TimeSpan * 3,
                () => React(MascotCue.Finish)) : null;
        if (state.Mood == MascotMood.Looking) { blink?.Dispose(); ScheduleBlink(); }
        if (next.Mood != MascotMood.Sleepy && cue is not (MascotCue.Blink or MascotCue.Finish))
        {
            idle?.Dispose();
            idle = UiScheduler.Current.After(Dispatcher, Tokens.MascotRest, () => React(MascotCue.LongIdle));
        }
    }

    private void UpdateFace()
    {
        var mood = state.Mood;
        bool full = Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive;
        double eyes = mood switch { MascotMood.Blink => .10, MascotMood.Sleepy => .34, MascotMood.Surprised => 1.23, _ => 1 };
        double body = mood is MascotMood.Celebrate or MascotMood.Surprised ? 1.10 : 1;
        double oldEyes = eyelids.ScaleY, oldBody = character.ScaleY;
        eyelids.ScaleY = eyes;
        character.ScaleY = full ? body : 1;
        MotionEffects.Apply(eyelids, ScaleTransform.ScaleYProperty, full ? SpringAnimation.Bake(Tokens.Tap, oldEyes, eyes) : null);
        MotionEffects.Apply(character, ScaleTransform.ScaleYProperty,
            full ? SpringAnimation.Bake(Tokens.Wobble, oldBody, body) : null);
        mouth.Data = mood == MascotMood.Surprised ? new EllipseGeometry(new Point(12, 17.5), 1.7, 1.7)
            : mood is MascotMood.Celebrate or MascotMood.Looking
                ? Geometry(new Point(9.5, 16), new Point(12, 18), new Point(14.5, 16))
                : Geometry(new Point(10, 17), new Point(14, 17));
    }

    private void RefreshMode()
    {
        Stop();
        if (!IsLoaded || !IsVisible) return;
        state = new(MascotMood.Idle);
        UpdateFace();
        ScheduleBlink();
        idle = UiScheduler.Current.After(Dispatcher, Tokens.MascotRest, () => React(MascotCue.LongIdle));
    }

    private void ScheduleBlink()
    {
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive) return;
        blink = UiScheduler.Current.After(Dispatcher, Tokens.MascotBlink, () =>
        {
            if (!IsVisible || !IsLoaded) return;
            React(MascotCue.Blink);
            if (state.Mood != MascotMood.Sleepy) ScheduleBlink();
        });
    }

    private void Stop()
    {
        blink?.Dispose();
        idle?.Dispose();
        finish?.Dispose();
        blink = idle = finish = null;
        MotionEffects.Apply(character, ScaleTransform.ScaleYProperty, null);
        MotionEffects.Apply(eyelids, ScaleTransform.ScaleYProperty, null);
    }

    private static Path Add(Canvas canvas, string color, Geometry data, bool filled)
    {
        var path = new Path { Data = data, StrokeThickness = 1.15, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        path.SetResourceReference(filled ? Shape.FillProperty : Shape.StrokeProperty, color);
        canvas.Children.Add(path);
        return path;
    }

    private static StreamGeometry Geometry(params Point[] points)
    {
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(points[0], points.Length > 3, points.Length > 3);
            for (int i = 1; i < points.Length; i++) draw.LineTo(points[i], true, false);
        }
        shape.Freeze();
        return shape;
    }
}
