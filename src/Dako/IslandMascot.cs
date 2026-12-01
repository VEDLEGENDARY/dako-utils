using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako;

internal sealed class IslandMascot : Button
{
    private readonly RotateTransform orbit = new() { CenterX = 16, CenterY = 16 };
    private bool animating;
    private TimeSpan? started;

    internal IslandMascot()
    {
        var name = ShellStrings.Text("IslandMascotTitle");
        var holder = new StackPanel { Orientation = Orientation.Horizontal };
        var stage = new Canvas { Width = 32, Height = 32 };
        var face = new Ellipse { Width = 20, Height = 20, StrokeThickness = 1.5 };
        face.SetResourceReference(Shape.FillProperty, "Fill.Control");
        face.SetResourceReference(Shape.StrokeProperty, "Label.Secondary");
        Canvas.SetLeft(face, 6);
        Canvas.SetTop(face, 6);
        stage.Children.Add(face);
        foreach (var x in new[] { 12d, 18d })
        {
            var eye = new Ellipse { Width = 2, Height = 4 };
            eye.SetResourceReference(Shape.FillProperty, "Label.Primary");
            Canvas.SetLeft(eye, x);
            Canvas.SetTop(eye, 12);
            stage.Children.Add(eye);
        }
        var planet = new Canvas { Width = 32, Height = 32, RenderTransform = orbit };
        var dot = new Ellipse { Width = 5, Height = 5 };
        dot.SetResourceReference(Shape.FillProperty, "Accent");
        Canvas.SetLeft(dot, 13.5);
        planet.Children.Add(dot);
        stage.Children.Add(planet);
        holder.Children.Add(stage);
        var label = UtilityUi.Text(name);
        label.VerticalAlignment = VerticalAlignment.Center;
        holder.Children.Add(label);
        Content = holder;
        SetResourceReference(StyleProperty, "Surface.Action");
        AutomationProperties.SetName(this, name);
        HorizontalAlignment = HorizontalAlignment.Left;
        MouseEnter += (_, _) => Update();
        MouseLeave += (_, _) => Update();
        IsKeyboardFocusWithinChanged += (_, _) => Update();
        IsVisibleChanged += (_, _) => Update();
        Loaded += (_, _) => { Theme.Environment.Changed += Update; Update(); };
        Unloaded += (_, _) => { Theme.Environment.Changed -= Update; Stop(); };
    }

    private void Update()
    {
        if (!IsLoaded || !IsVisible || !Theme.Environment.MotionOn || !(IsMouseOver || IsKeyboardFocusWithin))
        {
            Stop();
            return;
        }
        if (animating) return;
        animating = true;
        CompositionTarget.Rendering += Draw;
    }

    private void Draw(object? sender, EventArgs args)
    {
        if (args is not RenderingEventArgs frame) return;
        started ??= frame.RenderingTime;
        orbit.Angle = (frame.RenderingTime - started.Value).TotalSeconds * 180 % 360;
    }

    private void Stop()
    {
        if (!animating) return;
        animating = false;
        started = null;
        CompositionTarget.Rendering -= Draw;
    }
}
