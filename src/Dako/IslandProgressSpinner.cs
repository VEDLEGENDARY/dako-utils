using System;
using Dako.Motion;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandProgressSpinner : FrameworkElement
{
    private readonly RotateTransform rotation = new(0, 8, 8);
    private readonly DrawingGroup spokes = new();

    public IslandProgressSpinner()
    {
        Width = Height = 16;
        IsHitTestVisible = false;
        for (int index = 0; index < 12; index++)
        {
            var spoke = new GeometryDrawing(new SolidColorBrush(Color.FromArgb((byte)(40 + index * 19), 255, 255, 255)),
                null, new RectangleGeometry(new Rect(7.25, 1, 1.5, 4), 0.75, 0.75));
            var segment = new DrawingGroup { Transform = new RotateTransform(index * 30, 8, 8) };
            segment.Children.Add(spoke);
            spokes.Children.Add(segment);
        }
        spokes.Freeze();
        rotation.Changed += RotationChanged;
        Loaded += (_, _) => { Theme.Environment.Changed += StartMotion; StartMotion(); };
        IsVisibleChanged += (_, _) =>
        {
            if (IsLoaded && IsVisible) StartMotion();
            else rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        };
        Unloaded += (_, _) =>
        {
            Theme.Environment.Changed -= StartMotion;
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        };
    }

    private void StartMotion()
    {
        if (!IsLoaded || !IsVisible || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
        {
            MotionEffects.Apply(rotation, RotateTransform.AngleProperty, null);
            return;
        }
        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(1), RepeatBehavior = RepeatBehavior.Forever };
        for (int index = 0; index < 12; index++)
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(index * 30, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(index / 12d))));
        rotation.BeginAnimation(RotateTransform.AngleProperty, animation);
    }

    private void RotationChanged(object? sender, EventArgs args) => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.PushTransform(rotation);
        drawingContext.DrawDrawing(spokes);
        drawingContext.Pop();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SpinnerPeer(this);

    private sealed class SpinnerPeer(IslandProgressSpinner owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(IslandProgressSpinner);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
        protected override string GetNameCore() => AutomationProperties.GetName(Owner) is { Length: > 0 } name
            ? name : ShellStrings.Text("IslandDownloading");
    }
}
