using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Dako.Controls;
using Dako.Core;
using Dako.Motion;

namespace Dako.Tests;

internal static class MotionVisualChecks
{
    internal static void Verify(Dako.Theme.ThemeService theme)
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dako.sln")))
            root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Dako checkout is unavailable.");
        string output = Path.Combine(root, "tests", "Dako.Tests", "VisualBaselines");
        bool update = Environment.GetEnvironmentVariable("DAKO_UPDATE_VISUALS") == "1";
        if (update) Directory.CreateDirectory(output);

        var rendering = RenderOptions.ProcessRenderMode;
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        Dako.Theme.ThemeService.UseBlueAccent = true;
        try
        {
            foreach (int palette in new[] { 1, 3 })
            foreach (var mode in Enum.GetValues<MotionLevel>())
            {
                theme.Preview(palette);
                Dako.Theme.Environment.PreviewMotion(mode);
                var image = RenderSamples();
                var path = Path.Combine(output, $"{(palette == 1 ? "dark" : "contrast")}-{mode.ToString().ToLowerInvariant()}.png");
                if (update)
                {
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var file = File.Create(path);
                    png.Save(file);
                    continue;
                }
                using var baseline = File.OpenRead(path);
                var sample = BitmapFrame.Create(baseline, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                Compare(sample, image);
            }
        }
        finally
        {
            Dako.Theme.Environment.PreviewMotion(null);
            Dako.Theme.ThemeService.UseBlueAccent = false;
            theme.Preview(3);
            RenderOptions.ProcessRenderMode = rendering;
        }
        VerifyBoundSprings();
    }

    private static RenderTargetBitmap RenderSamples()
    {
        const int width = 400, height = 228;
        var root = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Rows = 3 };
        root.SetResourceReference(Panel.BackgroundProperty, "Glass.PlateSolid");
        for (int index = 0; index < 6; index++)
        {
            var controls = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
            var toggle = new Toggle { IsChecked = index is 2 or 3, IsEnabled = index != 4 };
            controls.Children.Add(toggle);
            toggle.ApplyTemplate();

            // Use the same template brush roles exercised by the interactive states.
            if (toggle.Template.FindName("Fill", toggle) is Border track)
            {
                if (index == 1) track.SetResourceReference(StateSurface.StrokeProperty, "Focus.Stroke");
                if (index == 2) track.SetResourceReference(StateSurface.FillProperty, "Fill.Pressed");
                if (index == 5) track.SetResourceReference(StateSurface.StrokeProperty, "Selection.Stroke");
            }
            var slider = new ModuleSlider { Value = 12 + 15 * index, IsEnabled = index != 4 };
            controls.Children.Add(slider);
            root.Children.Add(controls);
        }
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        return bitmap;
    }

    private static void Compare(BitmapSource expected, BitmapSource actual)
    {
        Assert.Equal(expected.PixelWidth, actual.PixelWidth);
        Assert.Equal(expected.PixelHeight, actual.PixelHeight);
        byte[] reference = Pixels(expected), rendered = Pixels(actual);
        int stride = actual.PixelWidth * 4;
        for (int index = 0; index < reference.Length; index++)
            if (Math.Abs(reference[index] - rendered[index]) > 3)
                Assert.Fail($"Pixel ({index % stride / 4}, {index / stride}) channel {index % 4}: expected {reference[index]}, saw {rendered[index]}.");

        static byte[] Pixels(BitmapSource source)
        {
            var format = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            int stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            format.CopyPixels(pixels, stride, 0);
            return pixels;
        }
    }

    private static void VerifyBoundSprings()
    {
        foreach (var (spec, reference) in new (SpringSpec Actual, SpringSpec Reference)[]
        {
            (Tokens.Tap, new(.18, .68)), (Tokens.Glide, new(.30, .80)), (Tokens.Settle, new(.38, .88)),
            (Tokens.Expand, new(.50, .72)), (Tokens.Collapse, new(.34, .95)), (Tokens.Wobble, new(.26, .45))
        })
        {
            var referenceCurve = reference.Retarget(0, 0, 1);
            var animation = SpringAnimation.Bake(spec, 0, 1);
            var scale = new ScaleTransform(1, 1);
            var clock = (AnimationClock)animation.CreateClock(hasControllableRoot: true);
            scale.ApplyAnimationClock(ScaleTransform.ScaleXProperty, clock);
            clock.Controller!.Begin();
            double duration = animation.Duration.TimeSpan.TotalSeconds;
            Assert.InRange(Math.Abs(duration - referenceCurve.SettleTime(.001)), 0, .0001);
            for (int frame = 0; frame * 2d / 120 < duration; frame++)
            {
                double time = frame * 2d / 120;
                clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(time), TimeSeekOrigin.BeginTime);
                double expected = referenceCurve.Sample(time).Value;
                Assert.InRange(Math.Abs(scale.ScaleX - expected), 0, .007);
                Assert.InRange(scale.ScaleX, -.005, 1 + reference.RestOvershoot + .004);
            }
            clock.Controller.SeekAlignedToLastTick(animation.Duration.TimeSpan, TimeSeekOrigin.BeginTime);
            Assert.InRange(Math.Abs(scale.ScaleX - 1), 0, .001);
        }
    }
}
