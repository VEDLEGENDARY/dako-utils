using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class Toggle : CheckBox
{
    private readonly TranslateTransform knobOffset = new();
    private readonly SpringDriver motion;

    public Toggle()
    {
        Style = ControlTheme.Get("ToggleStyle");
        motion = new SpringDriver(0, Spring.Press, value => knobOffset.X = value);
        Loaded += (_, _) => UpdateKnob(snap: true);
        Unloaded += (_, _) => UpdateKnob(snap: true);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Knob") is FrameworkElement knob)
            knob.RenderTransform = knobOffset;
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

    private void UpdateKnob(bool snap)
    {
        double offset = IsChecked switch { true => 16, null => 8, _ => 0 };
        if (snap)
            motion.SnapTo(offset);
        else
            motion.To(offset);
    }
}
