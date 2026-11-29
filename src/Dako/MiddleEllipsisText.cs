using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako;

internal sealed class MiddleEllipsisText : ContentControl
{
    private string fullText;
    private readonly TextBlock label = new();
    internal string Text => label.Text;
    internal string FullText
    {
        get => fullText;
        set
        {
            if (fullText == value)
                return;
            fullText = value;
            AutomationProperties.SetName(this, value);
            InvalidateMeasure();
        }
    }

    internal MiddleEllipsisText(string text)
    {
        fullText = text;
        label.Text = text;
        Content = label;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(this, text);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        UpdateText(constraint.Width);
        return base.MeasureOverride(constraint);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        UpdateText(arrangeBounds.Width);
        return base.ArrangeOverride(arrangeBounds);
    }

    private Typeface CurrentTypeface => new(FontFamily, FontStyle, FontWeight, FontStretch);

    internal double MeasureFullText() => MeasureText(fullText, CurrentTypeface, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void UpdateText(double width)
    {
        var face = CurrentTypeface;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        label.Text = Fit(fullText, width, candidate => MeasureText(candidate, face, dpi));
    }

    private double MeasureText(string text, Typeface face, double dpi) => new FormattedText(text,
        CultureInfo.CurrentUICulture, FlowDirection, face, FontSize, Foreground, dpi).WidthIncludingTrailingWhitespace;

    internal static string Fit(string text, double width, Func<string, double> measure)
    {
        if (measure(text) <= width)
            return text;
        if (measure("…") > width)
            return string.Empty;
        var characters = StringInfo.ParseCombiningCharacters(text);
        int lower = 0;
        int upper = characters.Length;
        while (lower < upper)
        {
            int kept = (lower + upper + 1) / 2;
            if (measure(Candidate(kept)) <= width)
                lower = kept;
            else
                upper = kept - 1;
        }
        return Candidate(lower);

        string Candidate(int kept)
        {
            int prefix = (kept + 1) / 2;
            int suffix = kept / 2;
            int prefixEnd = prefix < characters.Length ? characters[prefix] : text.Length;
            int suffixStart = suffix > 0 ? characters[characters.Length - suffix] : text.Length;
            return text[..prefixEnd] + "…" + text[suffixStart..];
        }
    }
}
