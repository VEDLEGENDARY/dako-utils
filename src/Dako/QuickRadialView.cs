using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Dako.Material;
using Dako.Motion;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class QuickRadialView
{
    private const double Center = 162;
    private const int PageSize = 8;
    private const double PlateDiameter = 300;
    private const double Outer = PlateDiameter / 2 - 4;
    private const double DeadZone = 40;

    internal static Window Create(string title, System.Drawing.Point cursor, AppSettings settings,
        IReadOnlyList<QuickAction> tools, Action<Window, QuickAction> execute)
    {
        var window = OverlayHost.Create(title, true, 324, 340, layered: true);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Grayscale);
        var canvas = new Canvas();
        var wheel = new Canvas { Width = 324, Height = 340 };
        var scale = new ScaleTransform(1, 1, Center, Center);
        wheel.RenderTransform = scale;
        canvas.Children.Add(wheel);
        window.Content = canvas;

        var plate = new GlassSurface { Width = PlateDiameter, Height = PlateDiameter, CornerRadius = new CornerRadius(PlateDiameter / 2),
            Elevation = Elevation.Floating, PointerSheen = false, IsHitTestVisible = false };

        Add(plate, Center - PlateDiameter / 2, Center - PlateDiameter / 2);
        var highlight = new Path { IsHitTestVisible = false, Opacity = 0 };
        highlight.SetResourceReference(Shape.FillProperty, "ShellSelection");
        var rotation = new RotateTransform(0, Center, Center);
        highlight.RenderTransform = rotation;
        wheel.Children.Add(highlight);

        var hub = new StackPanel { Width = 142 };
        var label = new TextBlock
        {
            Text = title, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 13, Margin = new Thickness(0, 0, 0, 3), IsHitTestVisible = false
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        hub.Children.Add(label);
        var back = new Button
        {
            Content = "Close", Style = OverlayHost.ShellStyle("ShellButton"), Padding = new Thickness(8, 3, 8, 3),
            FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center
        };
        hub.Children.Add(back);
        Add(hub, Center - hub.Width / 2, Center - 22);
        var ringElements = new Canvas { Width = 324, Height = 340 };
        wheel.Children.Add(ringElements);

        var profile = settings.RadialProfiles.FirstOrDefault(item => item.Id == settings.ActiveRadialProfile);
        QuickAction[] custom = profile is null ? [] : RadialProfiles.Resolve(profile, tools, settings.CommandShortcuts);
        var actions = custom.Length > 0 ? custom.ToList() : QuickToolsFeature.OrderFavorites(tools, settings.QuickPanelFavorites).ToList();
        var shortcuts = settings.CommandShortcuts.Select(item =>
            new QuickAction(item.Name, item.Open, item.Target, QuickCategory.Shortcuts)).ToArray();
        var slots = new List<Button>();
        var slotMotion = new List<(Point Anchor, SpringDriver Zoom)>();
        int page = 0;
        int selected = -1;
        bool inShortcuts = false;
        bool closing = false;
        var open = new SpringDriver(1, Tokens.Expand, ApplyScale, .002);
        var wedge = new SpringDriver(0, Tokens.Glide, value => highlight.Opacity = Math.Clamp(value, 0, 1), calmFade: true);
        var angleMotion = new SpringDriver(0, Tokens.Glide, value => rotation.Angle = value, .05);
        IDisposable? reveal = null;
        if (custom.Length == 0 && shortcuts.Length > 0)
            actions.Insert(Math.Min(6, actions.Count), new("Shortcuts", () =>
            {
                inShortcuts = true;
                page = 0;
                Render(focus: true);
            }, Category: QuickCategory.Shortcuts));

        back.Click += (_, _) =>
        {
            if (!inShortcuts)
            {
                Close();
                return;
            }
            inShortcuts = false;
            page = 0;
            Render(focus: true);
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key is Key.PageUp or Key.PageDown) ChangePage(page + (e.Key == Key.PageUp ? -1 : 1));
            else if (slots.Count != 0 && e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
            {
                int focus = slots.FindIndex(button => button.IsKeyboardFocused);
                int direction = e.Key is Key.Right or Key.Down ? 1 : -1;
                slots[focus < 0 ? (direction > 0 ? 0 : slots.Count - 1) :
                    (focus + slots.Count + direction) % slots.Count].Focus();
            }
            else return;
            e.Handled = true;
        };
        var screen = Forms.Screen.FromPoint(cursor);
        HwndSource? source = null;
        wheel.PreviewMouseMove += (_, e) => Magnify(e.GetPosition(wheel));
        wheel.MouseLeave += (_, _) => { foreach (var item in slotMotion) item.Zoom.To(1); };
        window.SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source?.AddHook(HitTest);
            Place();
        };
        window.Loaded += (_, _) =>
        {
            Place();
            if (Theme.Environment.Motion == MotionLevel.Calm) { MotionEffects.Enter(wheel); return; }
            if (Theme.Environment.Motion != MotionLevel.Full) return;
            open.SnapTo(.80);
            reveal = UiScheduler.Current.After(window.Dispatcher, Tokens.Stagger(1), () => open.To(1));
        };
        window.Closed += (_, _) =>
        {
            if (source is { IsDisposed: false }) source.RemoveHook(HitTest);
            reveal?.Dispose();
            open.Dispose();
            wedge.Dispose();
            angleMotion.Dispose();
            foreach (var item in slotMotion) item.Zoom.Dispose();
        };
        Render(focus: false);
        return window;

        IntPtr HitTest(IntPtr _, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int NcHitTest = 0x0084, Transparent = -1;
            if (message != NcHitTest || PresentationSource.FromVisual(canvas) is null)
                return IntPtr.Zero;
            var value = lParam.ToInt64();
            var point = canvas.PointFromScreen(new Point(unchecked((short)value), unchecked((short)(value >> 16))));
            for (DependencyObject? visual = canvas.InputHitTest(point) as DependencyObject; visual is not null;
                visual = visual is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(visual))
                if (visual is Button) return IntPtr.Zero;
            handled = true;
            return new IntPtr(Transparent);
        }

        void ApplyScale(double value) => scale.ScaleX = scale.ScaleY = value;

        void Place()
        {
            var work = screen.WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(window);
            int inset = (int)Math.Round(8 * dpi.DpiScaleX);
            var inside = System.Drawing.Rectangle.Inflate(work, -inset, -inset);
            var y = Math.Clamp(cursor.Y - (int)Math.Round(Center * dpi.DpiScaleY),
                inside.Top, Math.Max(inside.Top, inside.Bottom - (int)Math.Ceiling(window.Height * dpi.DpiScaleY)));
            var bounds = new System.Drawing.Rectangle(inside.Left, y, inside.Width, inside.Height);
            OverlayHost.Position(window, bounds, true, cursor.X, 0);
        }

        void Add(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            wheel.Children.Add(element);
        }

        void Render(bool focus)
        {
            slots.Clear();
            foreach (var item in slotMotion) item.Zoom.Dispose();
            slotMotion.Clear();
            ringElements.Children.Clear();
            selected = -1;
            wedge.SnapTo(0);
            IReadOnlyList<QuickAction> available = inShortcuts ? shortcuts : actions;
            back.Content = inShortcuts ? "Back to Tools" : "Close";
            label.Text = inShortcuts ? "Shortcuts" : title;
            var items = available.Skip(page * PageSize).Take(PageSize).ToArray();
            if (items.Length > 0) highlight.Data = Wedge(-Math.PI / 2, items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                int index = i;
                var item = items[i];
                double angle = -Math.PI / 2 + 2 * Math.PI * i / items.Length;
                var anchor = Polar(angle, 112);
                var slot = new Button
                {
                    Width = 56, Height = 56, ToolTip = item.Label, Style = OverlayHost.ShellStyle("RadialSlot"),
                    Content = new CommandResultIcon { DataContext = item, Background = Brushes.Transparent }
                };
                AutomationProperties.SetName(slot, item.Label);
                Canvas.SetLeft(slot, anchor.X - 28);
                Canvas.SetTop(slot, anchor.Y - 28);
                slot.MouseEnter += (_, _) => Select(index, item.Title);
                slot.MouseLeave += (_, _) => RestoreFocus();
                slot.GotKeyboardFocus += (_, _) => Select(index, item.Title);
                slot.LostKeyboardFocus += (_, _) => { if (!slot.IsMouseOver) Select(-1, inShortcuts ? "Shortcuts" : title); };
                slot.Click += (_, _) =>
                {
                    if (!inShortcuts && item.Category == QuickCategory.Shortcuts) item.Run();
                    else Close(item);
                };
                slots.Add(slot);
                var zoom = new ScaleTransform(1, 1);
                var travel = new TranslateTransform();
                var transforms = new TransformGroup();
                transforms.Children.Add(zoom);
                transforms.Children.Add(travel);
                slot.RenderTransform = transforms;
                slot.RenderTransformOrigin = new Point(.5, .5);
                slotMotion.Add((anchor, new SpringDriver(1, Tokens.Glide, value => zoom.ScaleX = zoom.ScaleY = value)));
                ringElements.Children.Add(slot);
                if (Theme.Environment.Motion == MotionLevel.Full)
                {
                    var origin = Polar(angle - .42, 26);
                    var delay = Tokens.Stagger(i);
                    MotionEffects.Apply(travel, TranslateTransform.XProperty, SpringAnimation.Bake(
                        Tokens.Expand.Retarget(origin.X - anchor.X, 0, 0), .08, -Center, Center, delay: delay));
                    MotionEffects.Apply(travel, TranslateTransform.YProperty, SpringAnimation.Bake(
                        Tokens.Expand.Retarget(origin.Y - anchor.Y, 0, 0), .08, -Center, Center, delay: delay));
                }
                MotionEffects.Enter(slot, i);
            }

            int pages = (available.Count + PageSize - 1) / PageSize;
            if (pages > 1)
            {
                var dots = new StackPanel { Orientation = Orientation.Horizontal };
                for (int i = 0; i < pages; i++)
                {
                    int index = i;
                    var dot = new Ellipse { Width = 6, Height = 6 };
                    dot.SetResourceReference(Shape.FillProperty, i == page ? "Accent" : "Label.Secondary");
                    var button = new Button
                    {
                        Width = 20, Height = 24, Style = OverlayHost.ShellStyle("RadialPage"), Content = dot
                    };
                    AutomationProperties.SetName(button, $"Radial page {i + 1} of {pages}");
                    button.Click += (_, _) => ChangePage(index);
                    dots.Children.Add(button);
                }
                Canvas.SetLeft(dots, Center - pages * 10);
                Canvas.SetTop(dots, Center + 151);
                ringElements.Children.Add(dots);
            }

            if (focus) slots.FirstOrDefault()?.Focus();
        }

        void RestoreFocus()
        {
            int focus = slots.FindIndex(button => button.IsKeyboardFocused);
            if (focus < 0) Select(-1, inShortcuts ? "Shortcuts" : title);
            else Select(focus, AutomationProperties.GetName(slots[focus]));
        }

        void Select(int index, string text)
        {
            if (index != selected)
            {
                bool starting = selected < 0 && wedge.Value < .02;
                selected = index;
                if (index >= 0)
                {
                    double delta = Math.IEEERemainder(360d * index / slots.Count - angleMotion.Value, 360);
                    double target = angleMotion.Value + delta;
                    if (starting) angleMotion.SnapTo(target);
                    else angleMotion.To(target);
                }
                wedge.To(index < 0 ? 0 : 1);
            }
            if (label.Text == text) return;
            label.Text = text;
            MotionEffects.Enter(label);
        }

        void Magnify(Point pointer)
        {
            if (Theme.Environment.Motion != MotionLevel.Full) return;
            foreach (var item in slotMotion)
            {
                double reach = Math.Max(0, 1 - (pointer - item.Anchor).Length / 92);
                item.Zoom.To(1 + .18 * reach * reach);
            }
        }

        void ChangePage(int next)
        {
            int available = inShortcuts ? shortcuts.Length : actions.Count;
            next = Math.Clamp(next, 0, Math.Max(0, (available - 1) / PageSize));
            if (next == page) return;
            page = next;
            Render(focus: true);
        }

        void Close(QuickAction? action = null)
        {
            if (closing) return;
            closing = true;
            reveal?.Dispose();
            open.Dispose();
            if (Theme.Environment.Motion == MotionLevel.Off)
            {
                Finish();
                return;
            }
            if (Theme.Environment.Motion == MotionLevel.Full)
            {
                var pop = SpringAnimation.Bake(Tokens.Wobble, open.Value, .92, velocity: .9);
                MotionEffects.Apply(scale, ScaleTransform.ScaleXProperty, pop);
                MotionEffects.Apply(scale, ScaleTransform.ScaleYProperty, pop);
            }
            var animation = Tokens.Fade(wheel.Opacity, 0);
            animation.Completed += (_, _) => { if (window.IsLoaded) Finish(); };
            MotionEffects.Apply(wheel, UIElement.OpacityProperty, animation);

            void Finish()
            {
                if (action is null) window.Close();
                else execute(window, action);
            }
        }
    }

    private static Point Polar(double angle, double radius) =>
        new(Center + Math.Cos(angle) * radius, Center + Math.Sin(angle) * radius);

    private static Geometry Wedge(double angle, int items)
    {
        if (items == 1)
        {
            var origin = new Point(Center, Center);
            var ring = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(origin, Outer, Outer), new EllipseGeometry(origin, DeadZone, DeadZone));
            ring.Freeze();
            return ring;
        }
        double half = Math.PI / items - .025;
        double start = angle - half;
        double end = angle + half;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(Polar(start, Outer), true, true);
            path.ArcTo(Polar(end, Outer), new Size(Outer, Outer), 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(Polar(end, DeadZone), true, false);
            path.ArcTo(Polar(start, DeadZone), new Size(DeadZone, DeadZone), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
