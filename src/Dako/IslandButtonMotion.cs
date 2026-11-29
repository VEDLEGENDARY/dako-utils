using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Motion;
using MotionSpring = Dako.Motion.Spring;

namespace Dako;

internal static class IslandButtonMotion
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool),
        typeof(IslandButtonMotion), new PropertyMetadata(false, EnabledChanged));
    public static readonly DependencyProperty LiftsProperty = DependencyProperty.RegisterAttached("Lifts", typeof(bool),
        typeof(IslandButtonMotion), new PropertyMetadata(true));
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(IslandButtonMotion));
    public static bool GetEnabled(DependencyObject value) => (bool)value.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject value, bool enabled) => value.SetValue(EnabledProperty, enabled);
    public static bool GetLifts(DependencyObject value) => (bool)value.GetValue(LiftsProperty);
    public static void SetLifts(DependencyObject value, bool lifts) => value.SetValue(LiftsProperty, lifts);

    private static void EnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not Button button)
            return;
        (button.GetValue(StateProperty) as State)?.Dispose();
        button.SetValue(StateProperty, (bool)args.NewValue ? new State(button) : null);
    }

    // Keyframe callers outside the button behavior still use this analytic spring.
    internal readonly record struct Spring(double From, double To, double Velocity, double Response, double Damping)
    {
        internal (double Value, double Velocity) Sample(double seconds)
        {
            double natural = 2 * Math.PI / Response;
            double decay = Damping * natural;
            double frequency = natural * Math.Sqrt(1 - Damping * Damping);
            double a = From - To;
            double b = (Velocity + decay * a) / frequency;
            double cos = Math.Cos(frequency * seconds);
            double sin = Math.Sin(frequency * seconds);
            double envelope = Math.Exp(-decay * seconds);
            return (To + envelope * (a * cos + b * sin),
                envelope * ((b * frequency - decay * a) * cos - (a * frequency + decay * b) * sin));
        }

        internal DoubleAnimationUsingKeyFrames Frames(double tolerance, bool opacity = false)
        {
            const double step = 1d / 120;
            double duration = step;
            for (double time = step; time <= 2; time += step)
            {
                var sample = Sample(time);
                if (Math.Abs(sample.Value - To) > tolerance || Math.Abs(sample.Velocity) > tolerance * 2 * Math.PI / Response)
                    duration = time + step;
            }
            var frames = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(duration), FillBehavior = FillBehavior.Stop };
            for (double time = 0; time < duration; time += step)
            {
                double value = Sample(time).Value;
                frames.KeyFrames.Add(new LinearDoubleKeyFrame(opacity ? Math.Clamp(value, 0, 1) : value,
                    KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time))));
            }
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(To, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(duration))));
            frames.Freeze();
            return frames;
        }
    }

    private sealed class State : IDisposable
    {
        private static readonly DependencyPropertyDescriptor Pressed = DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(Button))!;
        private readonly Button button;
        private readonly ScaleTransform scale = new(1, 1);
        private Transform? originalTransform;
        private Point originalOrigin;
        private double originalOpacity;
        private bool connected;
        private Border? hoverSurface;
        private SpringDriver? scaleDriver;
        private SpringDriver? opacityDriver;
        private SpringDriver? hoverDriver;
        private bool motion;

        internal State(Button button)
        {
            this.button = button;
            button.Loaded += Loaded;
            button.Unloaded += Unloaded;
            if (button.IsLoaded)
                Connect();
        }

        private void Loaded(object sender, RoutedEventArgs args) => Connect();
        private void Unloaded(object sender, RoutedEventArgs args) => Disconnect();

        private void Connect()
        {
            if (connected)
                return;
            connected = true;
            originalTransform = button.RenderTransform;
            originalOrigin = button.RenderTransformOrigin;
            originalOpacity = button.Opacity;
            button.ApplyTemplate();
            hoverSurface = button.Template?.FindName("Hover", button) as Border;
            scaleDriver = new SpringDriver(1, MotionSpring.Hover, value => scale.ScaleX = scale.ScaleY = value, .0001);
            opacityDriver = new SpringDriver(originalOpacity, MotionSpring.Hover, value =>
                button.SetCurrentValue(UIElement.OpacityProperty, Math.Clamp(value, 0, 1)), .0005);
            if (hoverSurface is { } surface)
                hoverDriver = new SpringDriver(surface.Opacity, MotionSpring.Hover, value =>
                    surface.SetCurrentValue(UIElement.OpacityProperty, Math.Clamp(value, 0, 1)), .0005);
            var group = new TransformGroup();
            group.Children.Add(originalTransform);
            group.Children.Add(scale);
            button.SetCurrentValue(UIElement.RenderTransformProperty, group);
            button.SetCurrentValue(UIElement.RenderTransformOriginProperty, new Point(.5, .5));
            button.MouseEnter += HoverChanged;
            button.MouseLeave += HoverChanged;
            button.IsEnabledChanged += EnabledStateChanged;
            Pressed.AddValueChanged(button, PressedChanged);
            motion = Theme.Environment.MotionOn;
            Theme.Environment.Changed += PreferenceChanged;
            Update(press: false, animate: false);
        }

        private void HoverChanged(object sender, MouseEventArgs args) => Update(press: false);
        private void PressedChanged(object? sender, EventArgs args) => Update(press: true);
        private void EnabledStateChanged(object sender, DependencyPropertyChangedEventArgs args) => Update(press: false, animate: false);
        private void PreferenceChanged()
        {
            bool enabled = Theme.Environment.MotionOn;
            if (motion == enabled)
                return;
            motion = enabled;
            Update(press: false, animate: false);
        }

        private void Update(bool press, bool animate = true)
        {
            bool active = button.IsEnabled && button.IsMouseOver;
            double targetScale = !motion || !GetLifts(button) ? 1 : button.IsPressed ? .965 : active ? 1.022 : 1;
            double targetOpacity = originalOpacity * (!button.IsEnabled ? .4 : button.IsPressed ? .8 : 1);
            var spring = press ? MotionSpring.Press : MotionSpring.Hover;
            Retarget(scaleDriver, targetScale);
            Retarget(opacityDriver, targetOpacity);
            Retarget(hoverDriver, active ? 1 : 0);

            void Retarget(SpringDriver? driver, double target)
            {
                if (animate && motion)
                    driver?.To(target, spring);
                else
                    driver?.SnapTo(target);
            }
        }

        private void Disconnect()
        {
            if (!connected)
                return;
            connected = false;
            button.MouseEnter -= HoverChanged;
            button.MouseLeave -= HoverChanged;
            button.IsEnabledChanged -= EnabledStateChanged;
            Pressed.RemoveValueChanged(button, PressedChanged);
            Theme.Environment.Changed -= PreferenceChanged;
            scaleDriver?.Dispose();
            opacityDriver?.Dispose();
            hoverDriver?.Dispose();
            scaleDriver = opacityDriver = hoverDriver = null;
            hoverSurface?.InvalidateProperty(UIElement.OpacityProperty);
            hoverSurface = null;
            scale.ScaleX = scale.ScaleY = 1;
            button.SetCurrentValue(UIElement.RenderTransformProperty, originalTransform);
            button.SetCurrentValue(UIElement.RenderTransformOriginProperty, originalOrigin);
            button.SetCurrentValue(UIElement.OpacityProperty, originalOpacity);
        }

        public void Dispose()
        {
            Disconnect();
            button.Loaded -= Loaded;
            button.Unloaded -= Unloaded;
        }
    }
}
