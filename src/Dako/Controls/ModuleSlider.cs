using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class ModuleSlider : Slider
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(ModuleSlider));

    public static readonly DependencyProperty AccentInkProperty = DependencyProperty.Register(nameof(AccentInk), typeof(Brush), typeof(ModuleSlider));
    public Brush? AccentInk { get => (Brush?)GetValue(AccentInkProperty); set => SetValue(AccentInkProperty, value); }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    private Track? track;
    private Thumb? thumb;
    private Popup? bubble;
    private RollingText? valueText;
    private SpringDriver? bubblePosition;
    private SpringDriver? thumbScale;
    private readonly ScaleTransform scale = new(1, 1);

    public ModuleSlider()
    {
        Style = ControlTheme.Get("ModuleSliderStyle");
        SetResourceReference(AccentInkProperty, "Accent");
        Maximum = 100;
        MinHeight = 32;
        AutoToolTipPlacement = AutoToolTipPlacement.None;
        var valueTip = new ToolTip();
        valueTip.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(Value))
        {
            Source = this,
            StringFormat = "{0:0.#}",
            ConverterCulture = CultureInfo.CurrentCulture
        });
        ToolTip = valueTip;
        Unloaded += (_, _) => EndDrag();
        IsVisibleChanged += (_, _) => { if (!IsVisible) EndDrag(); };
    }

    public override void OnApplyTemplate()
    {
        EndDrag();
        if (thumb is not null)
        {
            thumb.DragStarted -= DragStarted;
            thumb.DragCompleted -= DragCompleted;
        }
        base.OnApplyTemplate();
        track = GetTemplateChild("PART_Track") as Track;
        thumb = track?.Thumb;
        if (thumb is null) return;
        thumb.RenderTransform = scale;
        thumb.RenderTransformOrigin = new Point(.5, .5);
        thumb.DragStarted += DragStarted;
        thumb.DragCompleted += DragCompleted;
    }

    protected override void OnValueChanged(double before, double after)
    {
        base.OnValueChanged(before, after);
        if (bubble?.IsOpen != true) return;
        valueText?.Update(after.ToString("0.#", CultureInfo.CurrentCulture), after < before);
        bubblePosition?.To(BubbleX());
    }

    private void DragStarted(object sender, DragStartedEventArgs args)
    {
        if (track is null) return;
        if (bubble is null)
        {
            valueText = new RollingText();

            var plate = new Border { Child = valueText, Padding = new Thickness(7, 4, 7, 4),
                BorderThickness = new Thickness(1) };
            plate.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
            plate.SetResourceReference(Border.BorderBrushProperty, "Glass.Outline");
            plate.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
            bubble = new Popup { Child = plate, IsHitTestVisible = false, AllowsTransparency = true,
                Placement = PlacementMode.Custom, Focusable = false };
            bubble.CustomPopupPlacementCallback = (popupSize, _, offset) =>
                [new CustomPopupPlacement(new Point(offset.X - popupSize.Width / 2, -popupSize.Height - 4), PopupPrimaryAxis.Horizontal)];
            bubblePosition = new SpringDriver(0, Tokens.Glide, value => bubble.HorizontalOffset = value, .05);
            thumbScale = new SpringDriver(1, Tokens.Tap, value => scale.ScaleX = scale.ScaleY = value, .002);
        }
        valueText!.Ink = TryFindResource("Label.Primary") as Brush ?? SystemColors.ControlTextBrush;
        valueText.Update(Value.ToString("0.#", CultureInfo.CurrentCulture), false);
        bubble.PlacementTarget = track;
        bubblePosition!.SnapTo(BubbleX());
        bubble.IsOpen = true;
        thumbScale!.To(1.35);
    }

    private double BubbleX()
    {
        if (track is null || thumb is null) return 0;
        double ratio = Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0;
        if (IsDirectionReversed) ratio = 1 - ratio;
        return thumb.ActualWidth / 2 + ratio * Math.Max(0, track.ActualWidth - thumb.ActualWidth);
    }

    private void DragCompleted(object sender, DragCompletedEventArgs args) => EndDrag();

    private void EndDrag()
    {
        if (bubble is not null)
        {
            bubble.IsOpen = false;
            bubble.PlacementTarget = null;
        }
        bubblePosition?.Dispose();
        if (IsVisible && IsLoaded) thumbScale?.To(1);
        else thumbScale?.SnapTo(1);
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
