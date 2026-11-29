using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Dako.Controls;

internal sealed class ModuleSlider : Slider
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(ModuleSlider));

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public ModuleSlider()
    {
        Style = ControlTheme.Get("ModuleSliderStyle");
        Maximum = 100;
        AutoToolTipPlacement = AutoToolTipPlacement.TopLeft;
        var valueTip = new ToolTip();
        valueTip.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(Value))
        {
            Source = this,
            StringFormat = "{0:0.#}",
            ConverterCulture = CultureInfo.CurrentCulture
        });
        ToolTip = valueTip;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        int direction = e.Key switch
        {
            Key.Left => FlowDirection == FlowDirection.RightToLeft ? 1 : -1,
            Key.Right => FlowDirection == FlowDirection.RightToLeft ? -1 : 1,
            Key.Up => 1,
            Key.Down => -1,
            _ => 0
        };
        if (direction == 0 || (Keyboard.Modifiers & ~ModifierKeys.Shift) != 0)
        {
            base.OnPreviewKeyDown(e);
            return;
        }
        if (IsDirectionReversed)
            direction = -direction;
        double step = (Maximum - Minimum) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? .01 : .05);
        SetCurrentValue(ValueProperty, Value + direction * step);
        e.Handled = true;
    }
}
