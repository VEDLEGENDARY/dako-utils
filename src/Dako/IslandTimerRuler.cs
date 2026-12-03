using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;

namespace Dako;

internal sealed class IslandTimerRuler : Slider
{
    private double dragX;
    private double dragValue;
    private bool dragged;
    private bool keyboardFocus;
    private bool selecting;
    private double? wheelValue;
    private long lastWheel;
    private readonly SpringDriver detent;
    private readonly StreamGeometry marker = new();
    private Pen? focusPen;

    public IslandTimerRuler()
    {
        detent = new SpringDriver(0, Tokens.Tap, _ => InvalidateVisual(), .002, calmFade: true);
        Unloaded += (_, _) => detent.Dispose();
        IsVisibleChanged += (_, _) => { if (!IsVisible) detent.SnapTo(0); };
        Minimum = 1;
        Maximum = 180;
        SmallChange = 1;
        LargeChange = 10;
        TickFrequency = 1;
        IsSnapToTickEnabled = true;
        Height = 82;
        Style = OverlayHost.ShellStyle("TimerRuler");
        ValueChanged += (_, _) =>
        {
            if (!selecting)
            {
                wheelValue = null;
                if (IsMouseCaptured) ReleaseMouseCapture();
            }
            if (IsVisible && IsLoaded && Theme.Environment.Motion != MotionLevel.Off && !Theme.Environment.ContrastActive)
            {
                detent.SnapTo(1);
                detent.To(0);
            }
            InvalidateVisual();
        };
        IsEnabledChanged += (_, _) => { wheelValue = null; InvalidateVisual(); };
        IsKeyboardFocusedChanged += (_, _) => { keyboardFocus = IsKeyboardFocused; InvalidateVisual(); };
    }

    internal static double SelectionX(double selected, double width)
    {
        double inset = Math.Min(24, width / 2);
        double leading = (Math.Clamp(selected, 1, 180) - 1) * 14;
        double trailing = (180 - Math.Clamp(selected, 1, 180)) * 14;
        return leading + trailing <= width - 2 * inset
            ? (width - leading - trailing) / 2 + leading
            : Math.Min(inset + leading, Math.Max(width / 2, width - inset - trailing));
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        double scale = ActualHeight / 82;
        double selected = Math.Round(Value);
        double xSelected = SelectionX(selected, ActualWidth);
        var ink = ThemeInk.Warning;
        if (focusPen?.Brush != ink) focusPen = new Pen(ink, 1);
        drawing.PushOpacity(IsEnabled ? 1 : .4);
        for (int minute = 1; minute <= 180; minute++)
        {
            double x = xSelected + (minute - selected) * 14;
            if (x < -16 || x > ActualWidth + 16)
                continue;
            double fade = minute == selected ? 1 : Math.Clamp(Math.Min(x, ActualWidth - x) / Math.Max(1, ActualWidth * .12), 0, 1);
            double strength = minute <= selected ? 1 : SystemParameters.HighContrast ? .65 : .35;
            drawing.PushOpacity(fade * strength);
            drawing.DrawRoundedRectangle(ink, null, new Rect(x - 2, 26 * scale, 4, 38 * scale), 2, 2);
            if (minute == 1 || minute % 5 == 0)
            {
                string label = minute < 60 ? minute.ToString(CultureInfo.CurrentCulture) : $"{minute / 60}h{minute % 60:00}";
                var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
                    14, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawing.DrawText(text, new Point(x - text.Width / 2, 0));
            }
            drawing.Pop();
        }
        using (var path = marker.Open())
        {
            path.BeginFigure(new Point(xSelected, 70 * scale), true, true);
            path.LineTo(new Point(xSelected + 6, 80 * scale), true, false);
            path.LineTo(new Point(xSelected - 6, 80 * scale), true, false);
        }
        drawing.DrawGeometry(ink, null, marker);
        if (detent.Value > 0)
        {
            drawing.PushOpacity(Math.Clamp(detent.Value * .65, 0, .65));
            drawing.DrawRoundedRectangle(ink, null, new Rect(xSelected - 4, 25 * scale, 8, 41 * scale), 4, 4);
            drawing.Pop();
        }
        if (IsKeyboardFocused && keyboardFocus)
            drawing.DrawRoundedRectangle(null, focusPen, new Rect(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)), 7, 7);
        drawing.Pop();
        drawing.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs args)
    {
        if (!IsEnabled)
            return;
        Focus();
        keyboardFocus = false;
        InvalidateVisual();
        wheelValue = null;
        dragX = args.GetPosition(this).X;
        dragValue = Value;
        dragged = false;
        CaptureMouse();
        args.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs args)
    {
        if (!IsEnabled || !IsMouseCaptured || args.LeftButton != MouseButtonState.Pressed)
            return;
        double x = args.GetPosition(this).X;
        if (x == dragX)
            return;
        dragged = true;
        dragValue = Math.Clamp(dragValue - (x - dragX) / 14, Minimum, Maximum);
        dragX = x;
        SelectMinute(dragValue);
        args.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs args)
    {
        if (!IsMouseCaptured)
            return;
        if (!dragged && IsEnabled)
            SelectMinute(Value + (args.GetPosition(this).X - SelectionX(Value, ActualWidth)) / 14);
        ReleaseMouseCapture();
        args.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs args)
    {
        args.Handled = Scroll(-args.Delta, Environment.TickCount64);
    }

    internal bool Scroll(int delta, long now)
    {
        if (delta == 0 || !IsEnabled || IsMouseCaptured) return false;
        // Windows reports 120 units per detent and no gesture phases. Keep the
        // fraction through a burst so high-resolution wheels can move one tick.
        double start = wheelValue.HasValue && now - lastWheel < 250 ? wheelValue.Value : Value;
        double next = Math.Clamp(start + delta / 120d, Minimum, Maximum);
        wheelValue = delta % 120 == 0 ? null : next;
        lastWheel = now;
        SelectMinute(next);
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        keyboardFocus = true;
        wheelValue = null;
        InvalidateVisual();
        base.OnKeyDown(args);
    }

    private void SelectMinute(double value)
    {
        selecting = true;
        try { SetCurrentValue(ValueProperty, Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), Minimum, Maximum)); }
        finally { selecting = false; }
    }
}
