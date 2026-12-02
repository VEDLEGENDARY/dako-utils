using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako.Controls;

internal sealed class CalculationText : ContentControl
{
    private readonly RollingText reading = new(fontSize: 20, lineHeight: 25);

    public CalculationText()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        Content = reading;
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not QuickAction { Category: QuickCategory.Calculations } result) return;
            string value = result.Title;
            reading.Ink = (Brush?)TryFindResource("Label.Primary") ?? SystemColors.ControlTextBrush;
            bool down = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double next) &&
                double.TryParse(reading.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double current) && next < current;
            reading.Update(value, down);
        };
    }
}
