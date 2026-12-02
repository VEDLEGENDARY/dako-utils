using System;
using System.Windows;
using System.Windows.Media;

namespace Dako.Motion;

internal sealed class ColorSpring
{
    private readonly FrameworkElement owner;
    private readonly Func<bool>? enabled;
    private readonly SpringDriver progress;
    private Color target;
    private Lab from;
    private Lab to;
    private bool connected;

    internal SolidColorBrush Brush { get; }

    internal ColorSpring(FrameworkElement owner, Color initial, Func<bool>? enabled = null)
    {
        this.owner = owner;
        this.enabled = enabled;
        target = initial;
        Brush = new SolidColorBrush(initial);
        progress = new SpringDriver(1, Tokens.Glide, Draw, .005, calmFade: true);
        owner.Loaded += (_, _) => Connect();
        owner.Unloaded += (_, _) => Disconnect();
        owner.IsVisibleChanged += (_, _) => { if (!owner.IsVisible) Stop(); };
        if (owner.IsLoaded) Connect();
    }

    private void Connect()
    {
        if (connected) return;
        connected = true;
        Theme.Environment.Changed += RefreshMotionPreference;
    }

    private void Disconnect()
    {
        if (!connected) return;
        connected = false;
        Theme.Environment.Changed -= RefreshMotionPreference;
        Stop();
    }

    internal void Retarget(Color color)
    {
        if (target == color) return;
        var previous = Brush.Color;
        target = color;
        if (!CanAnimate()) { Stop(); return; }
        from = Lab.Read(previous.A == 0 ? Transparent(color) : previous);
        to = Lab.Read(color.A == 0 ? Transparent(previous) : color);
        progress.SnapTo(0);
        progress.To(1);
    }

    internal void RefreshMotionPreference()
    {
        if (!CanAnimate()) Stop();
    }

    internal void Stop() => progress.SnapTo(1);

    private bool CanAnimate() => owner.IsLoaded && owner.IsVisible && !Theme.Environment.ContrastActive &&
        Theme.Environment.Motion != MotionLevel.Off && (enabled?.Invoke() ?? true);

    private void Draw(double value) =>
        Brush.Color = value >= 1 ? target : from.Mix(to, Math.Clamp(value, 0, 1)).ToColor();

    private static Color Transparent(Color color) => color with { A = 0 };

    private static Color ToScRgb(float alpha, float red, float green, float blue) =>
        new Color { ScA = alpha, ScR = red, ScG = green, ScB = blue };

    private readonly record struct Lab(double Light, double RedGreen, double BlueYellow, double Alpha)
    {
        internal static Lab Read(Color color)
        {
            double r = color.ScR, g = color.ScG, b = color.ScB;
            double l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
            double m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
            double s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
            return new(.2104542553 * l + .7936177850 * m - .0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
                .0259040371 * l + .7827717662 * m - .8086757660 * s, color.ScA);
        }

        internal Lab Mix(Lab other, double amount) => new(Lerp(Light, other.Light, amount),
            Lerp(RedGreen, other.RedGreen, amount), Lerp(BlueYellow, other.BlueYellow, amount),
            Lerp(Alpha, other.Alpha, amount));

        internal Color ToColor()
        {
            double l = Cube(Light + .3963377774 * RedGreen + .2158037573 * BlueYellow);
            double m = Cube(Light - .1055613458 * RedGreen - .0638541728 * BlueYellow);
            double s = Cube(Light - .0894841775 * RedGreen - 1.2914855480 * BlueYellow);
            return ToScRgb((float)Alpha, Channel(4.0767416621 * l - 3.3077115913 * m + .2309699292 * s),
                Channel(-1.2684380046 * l + 2.6097574011 * m - .3413193965 * s),
                Channel(-.0041960863 * l - .7034186147 * m + 1.7076147010 * s));
        }

        private static double Cube(double value) => value * value * value;
        private static float Channel(double value) => (float)Math.Clamp(value, 0, 1);
        private static double Lerp(double from, double to, double amount) => from + (to - from) * amount;
    }
}
