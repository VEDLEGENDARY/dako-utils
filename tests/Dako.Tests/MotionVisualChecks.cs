using System.Globalization;
using System.Reflection;
using System.Windows.Controls.Primitives;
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
            foreach (int palette in new[] { 1, 2, 3 })
            foreach (var mode in Enum.GetValues<MotionLevel>())
            {
                theme.Preview(palette);
                Dako.Theme.Environment.PreviewMotion(mode);
                var image = RenderSamples();
                var path = Path.Combine(output, $"{(palette == 1 ? "dark" : palette == 2 ? "light" : "contrast")}-{mode.ToString().ToLowerInvariant()}.png");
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
        VerifyInFlight(theme, output, update);
        VerifyBoundSprings(output, update);
    }

    private static RenderTargetBitmap RenderSamples()
    {
        const int width = 480, height = 960;
        var root = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Rows = 3 };
        root.SetResourceReference(Panel.BackgroundProperty, "Glass.PlateSolid");
        for (int index = 0; index < 6; index++)
        {
            var controls = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
            var toggle = new Toggle { IsChecked = index is 2 or 3, IsEnabled = index != 4 };
            controls.Children.Add(toggle);
            toggle.ApplyTemplate();

            if (index == 1) Force(toggle, typeof(UIElement), UIElement.IsMouseOverProperty);
            if (index == 2) Force(toggle, typeof(ButtonBase), ButtonBase.IsPressedProperty);
            if (index == 5) Force(toggle, typeof(UIElement), UIElement.IsKeyboardFocusedProperty);

            var button = new Button { Height = 16, IsEnabled = index != 4,
                Style = ControlTheme.Get("SmallIconButtonStyle") };
            if (index == 1) Force(button, typeof(UIElement), UIElement.IsMouseOverProperty);
            if (index == 2) Force(button, typeof(ButtonBase), ButtonBase.IsPressedProperty);
            if (index == 5) Force(button, typeof(UIElement), UIElement.IsKeyboardFocusedProperty);
            controls.Children.Add(button);
            var slider = new ModuleSlider { Value = 12 + 15 * index, IsEnabled = index != 4 };
            if (index == 1) Force(slider, typeof(UIElement), UIElement.IsMouseOverProperty);
            if (index == 5) Force(slider, typeof(UIElement), UIElement.IsKeyboardFocusedProperty);
            controls.Children.Add(slider);

            var segment = new SegmentedControl { Height = 26, IsEnabled = index != 4 };
            segment.Items.Add(new ListBoxItem());
            segment.Items.Add(new ListBoxItem());
            segment.SelectedIndex = index == 3 ? 1 : 0;
            controls.Children.Add(segment);
            var popup = new PopUpButton { Height = 20, IsEnabled = index != 4 };
            controls.Children.Add(popup);
            var search = new SearchField("") { Height = 28, IsEnabled = index != 4 };
            if (index == 5) Force(search.Editor, typeof(UIElement), UIElement.IsKeyboardFocusedProperty);
            controls.Children.Add(search);
            if (index == 1) Force(popup, typeof(UIElement), UIElement.IsMouseOverProperty);

            var list = new ListBox { Height = 24, Style = OverlayHost.ShellStyle("ShellList"), IsEnabled = index != 4 };
            var row = new ListBoxItem { IsSelected = index == 3 };
            list.Items.Add(row);
            if (index == 1) Force(row, typeof(UIElement), UIElement.IsMouseOverProperty);
            controls.Children.Add(list);

            var bar = new ProgressBar { Height = 8, Value = 60 };
            bar.SetResourceReference(FrameworkElement.StyleProperty, "Surface.Progress");
            controls.Children.Add(bar);
            controls.Children.Add(FeaturePreview.Island(compact: index != 3, attached: index == 3, rounded: index != 4));
            root.Children.Add(controls);
        }
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        return bitmap;
    }

    private static void Force(DependencyObject element, Type owner, DependencyProperty property)
    {
        var key = owner.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(field => field.FieldType == typeof(DependencyPropertyKey))
            .Select(field => (DependencyPropertyKey?)field.GetValue(null))
            .Single(candidate => candidate?.DependencyProperty == property)!;
        element.SetValue(key, true);
        Assert.Equal(true, element.GetValue(property));
    }

    private static void VerifyInFlight(Dako.Theme.ThemeService theme, string directory, bool update)
    {
        Action<TimeSpan>? advance = null;
        var clock = new FrameClock(action => advance = action, _ => advance = null);
        using var scope = MotionClock.UseDeterministicClock(clock);
        Dako.Theme.ThemeService.UseBlueAccent = true;
        theme.Preview(1);
        Dako.Theme.Environment.PreviewMotion(MotionLevel.Full);
        try
        {
            var root = new Canvas { Width = 240, Height = 164 };
            root.SetResourceReference(Panel.BackgroundProperty, "Glass.PlateSolid");
            var pill = new SelectionPill();
            pill.SetResourceReference(Border.BackgroundProperty, "Accent");
            root.Children.Add(pill);
            pill.Move(new Rect(9, 8, 32, 12));
            pill.Move(new Rect(146, 8, 60, 12));
            var digits = new RollingText { Width = 94, Height = 18 };
            Canvas.SetLeft(digits, 24);
            Canvas.SetTop(digits, 27);
            root.Children.Add(digits);
            digits.Update("24", false);
            digits.Update("75", false);
            var body = new IslandBody(new Size(64, 22), false, 2) { Width = 220, Height = 52 };
            body.SetResourceReference(Panel.BackgroundProperty, "Island.Body");
            Canvas.SetTop(body, 47);
            root.Children.Add(body);
            using var morph = new SpringDriver(64, Tokens.Expand, width => body.SetValue(IslandBody.DrawnWidthProperty, width), .05);
            morph.To(190);
            var visual = new Border();
            visual.SetResourceReference(Border.BackgroundProperty, "Selection.Stroke");
            root.Children.Add(visual);
            var desktop = new System.Drawing.Rectangle(-1080, -300, 3000, 1920);
            var screen = DisplayMap.Project(new System.Drawing.Rectangle(-1080, 0, 1080, 1920), desktop, new Size(90, 44));
            var from = new System.Drawing.Rectangle(8, 105, (int)screen.Width, (int)screen.Height);
            var target = new System.Drawing.Rectangle(125, 112, 92, 40);
            using var tiling = new SpringDriver(0, Tokens.Glide, amount =>
            {
                var bounds = WindowTilingMotion.Between(from, target, amount);
                visual.Width = bounds.Width;
                visual.Height = bounds.Height;
                Canvas.SetLeft(visual, bounds.X);
                Canvas.SetTop(visual, bounds.Y);
            }, .003);
            tiling.To(1);

            var composite = new DrawingVisual();
            var digitFrames = new List<string> { "Frame,Digit,DepartingY,IncomingY,Opacity" };
            advance?.Invoke(TimeSpan.Zero);
            using (var drawing = composite.RenderOpen())
            {
                int index = 0;
                foreach (double fraction in new[] { .18, .35, .70 })
                {
                    double seconds = .30 * fraction;
                    advance?.Invoke(TimeSpan.FromSeconds(seconds));
                    CaptureDigitTravel(digits, index, digitFrames);
                    root.Measure(new Size(240, 164));
                    root.Arrange(new Rect(0, 0, 240, 164));
                    root.UpdateLayout();
                    var shot = new RenderTargetBitmap(240, 164, 96, 96, PixelFormats.Pbgra32);
                    shot.Render(root);
                    drawing.DrawImage(shot, new Rect(index++ * 240, 0, 240, 164));
                }
            }
            var output = new RenderTargetBitmap(720, 164, 96, 96, PixelFormats.Pbgra32);
            output.Render(composite);
            string path = Path.Combine(directory, "in-flight.png");
            string digitPath = Path.Combine(directory, "in-flight-digits.csv");
            if (update) File.WriteAllLines(digitPath, digitFrames);
            else Assert.Equal(File.ReadAllLines(digitPath), digitFrames);
            if (update)
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(output));
                using var file = File.Create(path);
                png.Save(file);
            }
            else
            {
                using var file = File.OpenRead(path);
                Compare(BitmapFrame.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), output,
                    (x, y) => x % 240 is >= 24 and < 118 && y is >= 27 and < 45);
            }
        }
        finally
        {
            Dako.Theme.Environment.PreviewMotion(null);
            Dako.Theme.ThemeService.UseBlueAccent = false;
            theme.Preview(3);
        }
    }

    private static void CaptureDigitTravel(RollingText digits, int frame, List<string> rows)
    {
        Assert.Equal(2, digits.Children.Count);
        int digit = 0;
        foreach (var cell in digits.Children.OfType<Grid>())
        {
            var departing = Assert.IsType<TextBlock>(cell.Children[0]);
            var incoming = Assert.IsType<TextBlock>(cell.Children[1]);
            double from = ((TranslateTransform)departing.RenderTransform).Y;
            double to = ((TranslateTransform)incoming.RenderTransform).Y;
            rows.Add(FormattableString.Invariant($"{frame},{digit++},{from:F3},{to:F3},{incoming.Opacity:F3}"));
        }
        Assert.Equal(2, digit);
    }

    private static void Compare(BitmapSource expected, BitmapSource actual, Func<int, int, bool>? skipPixel = null)
    {
        Assert.Equal(expected.PixelWidth, actual.PixelWidth);
        Assert.Equal(expected.PixelHeight, actual.PixelHeight);
        byte[] reference = Pixels(expected), rendered = Pixels(actual);
        int stride = actual.PixelWidth * 4;
        for (int index = 0; index < reference.Length; index++)
            if (Math.Abs(reference[index] - rendered[index]) > 3 &&
                !(skipPixel?.Invoke(index % stride / 4, index / stride) ?? false))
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

    private static void VerifyBoundSprings(string directory, bool update)
    {
        var rows = new List<string> { "Spring,Frame,Value" };
        int spring = 0;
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
            if (spring < 3)
                foreach (int frame in new[] { 0, 4, 8, 16 })
                {
                    clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(frame / 60d), TimeSeekOrigin.BeginTime);
                    rows.Add(FormattableString.Invariant($"{spring},{frame},{scale.ScaleX:F4}"));
                }
            spring++;
            clock.Controller.SeekAlignedToLastTick(animation.Duration.TimeSpan, TimeSeekOrigin.BeginTime);
            Assert.InRange(Math.Abs(scale.ScaleX - 1), 0, .001);
        }
        var path = Path.Combine(directory, "spring-frames.csv");
        if (update) File.WriteAllLines(path, rows);
        else Assert.Equal(File.ReadAllLines(path), rows);
    }
}
