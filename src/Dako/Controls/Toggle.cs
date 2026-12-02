using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class Toggle : CheckBox
{
    private readonly TranslateTransform knobOffset = new();
    private readonly SpringDriver motion;
    private readonly SpringDriver shape;
    private readonly ScaleTransform stretch = new(1, 1);

    public Toggle()
    {
        Style = ControlTheme.Get("ToggleStyle");
        motion = new SpringDriver(0, Tokens.Tap, value => knobOffset.X = value);
        shape = new SpringDriver(1, Tokens.Tap, value =>
        {
            stretch.ScaleX = value;
            stretch.ScaleY = 1 / value;
        }, .001);
        IsVisibleChanged += (_, _) => { if (!IsVisible) UpdateKnob(snap: true); };
        Loaded += (_, _) => UpdateKnob(snap: true);
        Unloaded += (_, _) => UpdateKnob(snap: true);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Knob") is FrameworkElement knob)
        {
            var transform = new TransformGroup();
            transform.Children.Add(stretch);
            transform.Children.Add(knobOffset);
            knob.RenderTransformOrigin = new Point(.5, .5);
            knob.RenderTransform = transform;
        }
        UpdateKnob(snap: true);
    }

    protected override void OnChecked(RoutedEventArgs e)
    {
        UpdateKnob(snap: !IsLoaded);
        base.OnChecked(e);
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        UpdateKnob(snap: !IsLoaded);
        base.OnUnchecked(e);
    }

    protected override void OnIndeterminate(RoutedEventArgs e)
    {
        UpdateKnob(snap: !IsLoaded);
        base.OnIndeterminate(e);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPressedProperty && shape is not null)
            UpdateKnob(snap: !IsLoaded || !IsVisible);
    }

    private void UpdateKnob(bool snap)
    {
        double offset = IsChecked switch { true => 16, null => 8, _ => 0 };
        bool full = Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive;
        if (snap || !full)
        {
            motion.SnapTo(offset);
            shape.SnapTo(1);
        }
        else
        {
            motion.To(offset);
            shape.To(IsPressed ? 1.17 : 1);
        }
    }
}
