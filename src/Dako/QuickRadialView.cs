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
using System.Windows.Threading;
using Dako.Motion;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class QuickRadialView
{
    private const double Center = 162;
    private const int PageSize = 8;
    private const double Outer = 146;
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

        var plate = new Ellipse { Width = 300, Height = 300, StrokeThickness = 1, IsHitTestVisible = false };
        plate.SetResourceReference(Shape.FillProperty, "Glass.PlateSolid");
        plate.SetResourceReference(Shape.StrokeProperty, "Glass.Edge");
        Add(plate, Center - 150, Center - 150);
        var highlight = new Path { IsHitTestVisible = false, Opacity = 0 };
        highlight.SetResourceReference(Shape.FillProperty, "ShellSelection");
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
        var wedges = new List<Geometry>();
        int page = 0;
        int selected = -1;
        bool inShortcuts = false;
        bool closing = false;
        var open = new SpringDriver(1, new Spring(.36, .75), ApplyScale, .002);
        var wedge = new SpringDriver(0, new Spring(.20, .86), value => highlight.Opacity = Math.Clamp(value, 0, 1));
        var reveal = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(25) };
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
        reveal.Tick += (_, _) => { reveal.Stop(); open.To(1); };
        window.SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source?.AddHook(HitTest);
            Place();
        };
        window.Loaded += (_, _) =>
        {
            Place();
            if (!Theme.Environment.MotionOn) return;
            open.SnapTo(DeadZone * .2 / 112);
            reveal.Start();
        };
        window.Closed += (_, _) =>
        {
            if (source is { IsDisposed: false }) source.RemoveHook(HitTest);
            reveal.Stop();
            open.Dispose();
            wedge.Dispose();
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
            wedges.Clear();
            ringElements.Children.Clear();
            selected = -1;
            wedge.SnapTo(0);
            IReadOnlyList<QuickAction> available = inShortcuts ? shortcuts : actions;
            back.Content = inShortcuts ? "Back to Tools" : "Close";
            label.Text = inShortcuts ? "Shortcuts" : title;
            var items = available.Skip(page * PageSize).Take(PageSize).ToArray();
            for (int i = 0; i < items.Length; i++)
            {
                int index = i;
                var item = items[i];
                double angle = -Math.PI / 2 + 2 * Math.PI * i / items.Length;
                var anchor = Polar(angle, 112);
                var slot = new Button
                {
                    Width = 56, Height = 56, ToolTip = item.Label, Style = QuickSurfaceTheme.Style("RadialSlot"),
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
                wedges.Add(Wedge(angle, items.Length));
                ringElements.Children.Add(slot);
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
                        Width = 20, Height = 24, Style = QuickSurfaceTheme.Style("RadialPage"), Content = dot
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
                selected = index;
                if (index >= 0)
                {
                    highlight.Data = wedges[index];
                    wedge.SnapTo(0);
                }
                wedge.To(index < 0 ? 0 : 1);
            }
            if (label.Text == text) return;
            label.Text = text;
            if (Theme.Environment.MotionOn)
                label.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
                { FillBehavior = FillBehavior.Stop });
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
            reveal.Stop();
            open.Dispose();
            if (!Theme.Environment.MotionOn)
            {
                Finish();
                return;
            }
            var animation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(130))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            animation.Completed += (_, _) => { if (window.IsLoaded) Finish(); };
            wheel.BeginAnimation(UIElement.OpacityProperty, animation);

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
