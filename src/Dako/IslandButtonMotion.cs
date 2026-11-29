using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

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
        private Spring scaleSpring;
        private Spring opacitySpring;
        private Spring hoverSpring;
        private Border? hoverSurface;
        private AnimationClock? scaleClock;
        private AnimationClock? opacityClock;
        private AnimationClock? hoverClock;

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
            hoverSpring = new Spring(hoverSurface?.Opacity ?? 0, hoverSurface?.Opacity ?? 0, 0, .32, .75);
            var group = new TransformGroup();
            group.Children.Add(originalTransform);
            group.Children.Add(scale);
            button.SetCurrentValue(UIElement.RenderTransformProperty, group);
            button.SetCurrentValue(UIElement.RenderTransformOriginProperty, new Point(.5, .5));
            button.MouseEnter += HoverChanged;
            button.MouseLeave += HoverChanged;
            button.IsEnabledChanged += EnabledStateChanged;
            Pressed.AddValueChanged(button, PressedChanged);
            SystemParameters.StaticPropertyChanged += PreferenceChanged;
            Update(press: false, animate: false);
        }

        private void HoverChanged(object sender, MouseEventArgs args) => Update(press: false);
        private void PressedChanged(object? sender, EventArgs args) => Update(press: true);
        private void EnabledStateChanged(object sender, DependencyPropertyChangedEventArgs args) => Update(press: false, animate: false);
        private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
                button.Dispatcher.InvokeAsync(() => { if (connected) Update(press: false, animate: false); });
        }

        private void Update(bool press, bool animate = true)
        {
            bool motion = SystemParameters.ClientAreaAnimation;
            bool active = button.IsEnabled && button.IsMouseOver;
            double targetScale = !motion || !GetLifts(button) ? 1 : button.IsPressed ? .965 : active ? 1.022 : 1;
            double targetOpacity = originalOpacity * (!button.IsEnabled ? .4 : button.IsPressed ? .8 : 1);
            double response = press ? .28 : .32;
            double damping = press ? .7 : .75;
            var nextScale = new Spring(scale.ScaleX, targetScale, CurrentVelocity(scaleSpring, scaleClock), response, damping);
            var nextOpacity = new Spring(button.Opacity, targetOpacity, CurrentVelocity(opacitySpring, opacityClock), response, damping);
            var nextHover = new Spring(hoverClock?.CurrentState == ClockState.Active ? hoverSurface?.Opacity ?? 0 : hoverSpring.To,
                active ? 1 : 0, CurrentVelocity(hoverSpring, hoverClock), response, damping);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            button.BeginAnimation(UIElement.OpacityProperty, null);
            hoverSurface?.BeginAnimation(UIElement.OpacityProperty, null);
            scale.ScaleX = scale.ScaleY = targetScale;
            button.SetCurrentValue(UIElement.OpacityProperty, targetOpacity);
            scaleClock = opacityClock = hoverClock = null;
            scaleSpring = nextScale;
            opacitySpring = nextOpacity;
            hoverSpring = nextHover;
            if (!animate || !motion)
                return;
            if (nextScale.From != nextScale.To || nextScale.Velocity != 0)
            {
                scaleClock = (AnimationClock)nextScale.Frames(.0001).CreateClock(true);
                scale.ApplyAnimationClock(ScaleTransform.ScaleXProperty, scaleClock);
                scale.ApplyAnimationClock(ScaleTransform.ScaleYProperty, scaleClock);
            }
            if (nextOpacity.From != nextOpacity.To || nextOpacity.Velocity != 0)
            {
                opacityClock = (AnimationClock)nextOpacity.Frames(.0005, opacity: true).CreateClock(true);
                button.ApplyAnimationClock(UIElement.OpacityProperty, opacityClock);
            }
            if (hoverSurface is not null && (nextHover.From != nextHover.To || nextHover.Velocity != 0))
            {
                hoverClock = (AnimationClock)nextHover.Frames(.0005, opacity: true).CreateClock(true);
                hoverSurface.ApplyAnimationClock(UIElement.OpacityProperty, hoverClock);
            }
        }

        private static double CurrentVelocity(Spring spring, AnimationClock? clock) => clock?.CurrentState == ClockState.Active
            ? spring.Sample(clock.CurrentTime?.TotalSeconds ?? 0).Velocity : 0;

        private void Disconnect()
        {
            if (!connected)
                return;
            connected = false;
            button.MouseEnter -= HoverChanged;
            button.MouseLeave -= HoverChanged;
            button.IsEnabledChanged -= EnabledStateChanged;
            Pressed.RemoveValueChanged(button, PressedChanged);
            SystemParameters.StaticPropertyChanged -= PreferenceChanged;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            button.BeginAnimation(UIElement.OpacityProperty, null);
            hoverSurface?.BeginAnimation(UIElement.OpacityProperty, null);
            scale.ScaleX = scale.ScaleY = 1;
            scaleClock = opacityClock = hoverClock = null;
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
