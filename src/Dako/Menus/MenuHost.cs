using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.Material;
using Dako.Controls;
using Dako.Motion;
using Forms = System.Windows.Forms;
using PixelPoint = System.Drawing.Point;
using PixelRect = System.Drawing.Rectangle;
using ThemeEnvironment = Dako.Theme.Environment;

namespace Dako.Menus;

internal sealed class MenuHost : IDisposable
{
    private readonly List<Level> levels = [];
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private IDisposable? hover;
    private readonly DispatcherTimer blink = new(DispatcherPriority.Input);
    private readonly HashSet<MenuInputCapture> captures = [];
    private MenuInputCapture? activeCapture;
    private IDisposable? foregroundEvents;
    private PixelRect[] bounds = [];
    private char[] mnemonics = [];
    private PixelRect anchorBounds;
    private Action? onBlink;
    private int session;
    private string prefix = "";
    private long lastCharacter;

    internal MenuHost()
    {
        blink.Tick += (_, _) =>
        {
            blink.Stop();
            var action = onBlink;
            onBlink = null;
            action?.Invoke();
        };
    }

    internal bool IsOpen => levels.Count != 0;
    internal event Action? Closed;
    internal FrameworkElement? Anchor { get; private set; }
    internal Action<int>? SwitchMenu { get; set; }

    internal void Show(FrameworkElement anchor, IReadOnlyList<MenuEntry> entries,
        InputHookService? input, bool keyboard = false)
    {
        Close();
        if (entries.Count == 0 || !anchor.IsVisible || PresentationSource.FromVisual(anchor) is null)
            return;

        Anchor = anchor;
        anchorBounds = ScreenBounds(anchor);
        int opened = Volatile.Read(ref session);
        IntPtr foreground = WindowService.Foreground;
        try
        {
            activeCapture = new MenuInputCapture(input, ClassifyKey, key => Queue(opened, () => Navigate(key)),
                mouse => Mouse(mouse, opened), capture => captures.Remove(capture));
            captures.Add(activeCapture);
        }
        catch (Win32Exception error)
        {
            SettingsStore.Log(error);
            Close();
            return;
        }
        try { OpenLevel(entries, anchor, null, keyboard); }
        catch { Close(); throw; }
        try
        {
            foregroundEvents = WindowCatalog.WatchForeground(target =>
            {
                if (target != foreground)
                    Queue(opened, Close);
            });
        }
        catch (InvalidOperationException error) { SettingsStore.Log(error); }
    }

    internal void Close()
    {
        bool wasOpen = IsOpen;
        Interlocked.Increment(ref session);
        activeCapture?.Close();
        activeCapture = null;
        foregroundEvents?.Dispose();
        foregroundEvents = null;
        StopHover();
        blink.Stop();
        onBlink = null;
        prefix = "";
        Anchor = null;
        DismissFrom(0);
        RefreshInputState();
        if (wasOpen) Closed?.Invoke();
    }

    public void Dispose()
    {
        Close();
        foreach (var capture in captures.ToArray())
            capture.Dispose();
    }

    private void OpenLevel(IReadOnlyList<MenuEntry> entries, FrameworkElement anchor, MenuItemView? parent, bool keyboard)
    {
        var reference = ScreenBounds(anchor);
        var monitor = Forms.Screen.FromRectangle(reference).WorkingArea;
        double scale = VisualTreeHelper.GetDpi(anchor).DpiScaleX;
        var level = new Level(entries, parent, Math.Max(40, monitor.Height / scale - 24));
        foreach (var item in level.Items)
        {
            item.MouseEnter += (_, _) => HoverRow(level, item);
            item.MouseLeave += (_, _) =>
            {
                if (NextLevel(level)?.Parent == item)
                    BeginHoverDelay(() => HideChildren(level), Tokens.PanelFade.TimeSpan);
                else if (level.Selected == item)
                    StopHover();
            };
            item.Click += (_, _) =>
            {
                Select(level, item);
                Activate(level, item, false);
            };
        }
        level.Surface.MouseEnter += (_, _) =>
        {
            if (level.Parent is not null)
                StopHover();
        };
        level.Surface.MouseLeave += (_, _) =>
        {
            int index = levels.IndexOf(level);
            if (index > 0)
            {
                var parentLevel = levels[index - 1];
                BeginHoverDelay(() => HideChildren(parentLevel), Tokens.PanelFade.TimeSpan);
            }
        };
        levels.Add(level);
        level.PlaceAndShow(reference, monitor, scale);
        if (keyboard)
            Select(level, level.Items.FirstOrDefault(item => item.Entry.CanSelect), keyboard: true);
        RefreshInputState();
    }

    private void HoverRow(Level level, MenuItemView item)
    {
        if (blink.IsEnabled)
            return;
        Select(level, item);
        if (NextLevel(level)?.Parent == item)
        {
            StopHover();
            return;
        }
        if (item.Entry.HasSubmenu)
            BeginHoverDelay(() => Activate(level, item, false), Tokens.MenuIntent);
        else
            BeginHoverDelay(() => HideChildren(level), Tokens.PanelFade.TimeSpan);
    }

    private static void Select(Level level, MenuItemView? item, bool keyboard = false)
    {
        if (level.Selected == item && level.KeyboardSelection == keyboard)
            return;
        if (level.Selected != item)
            level.Selected?.Highlight(false);
        level.Selected = item is { Entry.CanSelect: true } ? item : null;
        level.KeyboardSelection = keyboard;
        level.Selected?.Highlight(true, keyboard);
        level.Highlight(level.Selected);
    }

    private void Activate(Level level, MenuItemView item, bool keyboard)
    {
        var entry = item.Entry;
        if (!entry.CanSelect || entry.StillValid?.Invoke() == false || blink.IsEnabled)
            return;

        StopHover();
        if (entry.HasSubmenu)
        {
            if (NextLevel(level) is { } open && open.Parent == item)
            {
                if (keyboard && open.Selected is null)
                    Select(open, open.Items.FirstOrDefault(child => child.Entry.CanSelect), keyboard: true);
                return;
            }
            HideChildren(level);
            var children = entry.OpenSubmenu is { } load ? load() : entry.Submenu;
            if (children is { Count: > 0 } && levels.Contains(level))
                OpenLevel(children, item, item, keyboard);
            return;
        }
        if (entry.Invoke is null)
            return;

        if ((ThemeEnvironment.Motion != Dako.Motion.MotionLevel.Full))
            Invoke();
        else
        {
            HideChildren(level);
            item.Highlight(false);
            level.Highlight(null);
            BeginBlink(() =>
            {
                item.Highlight(true, keyboard || level.KeyboardSelection);
                level.Highlight(item);
                BeginBlink(Invoke);
            });
        }

        void Invoke()
        {
            Close();
            if (entry.StillValid?.Invoke() != false)
                entry.Invoke();
        }
    }

    private void BeginBlink(Action action)
    {
        onBlink = action;
        blink.Interval = TimeSpan.FromMilliseconds(50);
        blink.Start();
    }

    private void BeginHoverDelay(Action action, TimeSpan delay)
    {
        StopHover();
        hover = UiScheduler.Current.After(dispatcher, delay, () =>
        {
            hover = null;
            action();
        });
    }

    private void StopHover()
    {
        hover?.Dispose();
        hover = null;
    }

    private Level? NextLevel(Level level)
    {
        int next = levels.IndexOf(level) + 1;
        return next > 0 && next < levels.Count ? levels[next] : null;
    }

    private void HideChildren(Level level)
    {
        int index = levels.IndexOf(level);
        if (index < 0)
            return;
        DismissFrom(index + 1);
        RefreshInputState();
    }

    private void DismissFrom(int index)
    {
        for (int i = levels.Count - 1; i >= index; i--)
        {
            var level = levels[i];
            levels.RemoveAt(i);
            level.Close();
        }
    }

    private void RefreshInputState()
    {
        Volatile.Write(ref bounds, Anchor is null ? [] : [anchorBounds, .. levels.Select(level => level.Bounds)]);
        Volatile.Write(ref mnemonics, levels.Count == 0 ? [] : levels[^1].Items
            .Where(item => item.Entry.CanSelect && item.Entry.Mnemonic.HasValue)
            .Select(item => char.ToUpperInvariant(item.Entry.Mnemonic!.Value)).ToArray());
    }

    private bool Mouse(InputHookService.InputEvent mouse, int opened)
    {
        if (mouse.Message is 0x0201 or 0x0204 or 0x0207 or 0x020B)
        {
            var position = Forms.Cursor.Position;
            if (!Array.Exists(Volatile.Read(ref bounds), rect => rect.Contains(position)))
                Queue(opened, Close);
        }
        return false;
    }

    private MenuKeystroke? ClassifyKey(InputHookService.InputEvent key)
    {
        if (InputInjection.Held(0x11) || InputInjection.Held(0x5B) || InputInjection.Held(0x5C))
            return null;
        int code = key.Code;
        bool alt = (key.Flags & 0x20) != 0;
        bool shift = InputInjection.Held(0x10);
        bool printable = code is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x6F
            or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2;
        char character = printable ? ReadCharacter(code, shift) : '\0';
        if (alt)
            return character != '\0' && Volatile.Read(ref mnemonics).Contains(char.ToUpperInvariant(character))
                ? new MenuKeystroke(code, character, true, shift)
                : null;
        return printable || code is 0x08 or 0x09 or 0x0C or 0x0D or 0x1B or >= 0x20 and <= 0x28 or 0x2D or 0x2E
            ? new MenuKeystroke(code, character, false, shift)
            : null;
    }

    private void Queue(int opened, Action action)
    {
        dispatcher.BeginInvoke(() =>
        {
            if (opened == Volatile.Read(ref session) && IsOpen)
                action();
        }, DispatcherPriority.Input);
    }

    private void Navigate(MenuKeystroke key)
    {
        int code = key.Code;
        char character = key.Character;
        if (blink.IsEnabled && code != 0x1B)
            return;
        StopHover();
        var level = levels[^1];
        if (key.Alt)
        {
            var match = level.Items.FirstOrDefault(item => item.Entry.CanSelect &&
                item.Entry.Mnemonic is char mnemonic && char.ToUpperInvariant(mnemonic) == char.ToUpperInvariant(character));
            if (match is not null)
            {
                Select(level, match, keyboard: true);
                Activate(level, match, true);
            }
            return;
        }
        switch (code)
        {
            case 0x1B:
            case 0x25:
                if (levels.Count > 1)
                    HideChildren(levels[^2]);
                else if (code == 0x1B)
                    Close();
                else
                    SwitchMenu?.Invoke(-1);
                return;
            case 0x27:
                if (level.Selected is { Entry.HasSubmenu: true } submenu)
                    Activate(level, submenu, true);
                else if (levels.Count == 1)
                    SwitchMenu?.Invoke(1);
                return;
            case 0x0D:
            case 0x20:
                if (level.Selected is { } selection)
                    Activate(level, selection, true);
                return;
            case 0x08:
                if (prefix.Length > 0)
                {
                    prefix = prefix[..^1];
                    if (prefix.Length > 0 && FindPrefix(prefix) is { } previous)
                        FocusRow(previous);
                }
                return;
            case 0x0C:
            case 0x2D:
            case 0x2E:
                prefix = "";
                return;
            case 0x09:
            case 0x21:
            case 0x22:
            case 0x23:
            case 0x24:
            case 0x26:
            case 0x28:
                var items = level.Items.Where(item => item.Entry.CanSelect).ToArray();
                if (items.Length == 0)
                    return;
                int current = Array.IndexOf(items, level.Selected);
                int previousIndex = current <= 0 ? items.Length - 1 : current - 1;
                int index = code switch
                {
                    0x21 => Math.Max(0, current - level.PageRows),
                    0x22 => Math.Min(items.Length - 1, current + level.PageRows),
                    0x23 => items.Length - 1,
                    0x24 => 0,
                    0x26 => previousIndex,
                    0x09 when key.Shift => previousIndex,
                    _ => (current + 1) % items.Length
                };
                FocusRow(items[index]);
                return;
            default:
                if (character == '\0') return;
                long timestamp = Environment.TickCount64;
                prefix = timestamp - lastCharacter > 700 ? character.ToString() : prefix + character;
                lastCharacter = timestamp;
                var match = FindPrefix(prefix);
                if (match is null && prefix.Length > 1)
                    match = FindPrefix(prefix = character.ToString());
                if (match is not null)
                    FocusRow(match);
                return;
        }

        MenuItemView? FindPrefix(string text) => level.Items.FirstOrDefault(item => item.Entry.CanSelect &&
            item.Entry.Title?.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) == true);
        void FocusRow(MenuItemView row)
        {
            Select(level, row, keyboard: true);
            row.BringIntoView();
        }
    }

    private static char ReadCharacter(int key, bool shift)
    {
        var state = new byte[256];
        if (shift)
            state[0x10] = 0x80;
        if (key is >= 0x60 and <= 0x69)
            state[0x90] = 1;
        var buffer = new char[8];
        var thread = GetWindowThreadProcessId(WindowService.Foreground, IntPtr.Zero);
        int count = ToUnicodeEx((uint)key, 0, state, buffer, buffer.Length, 4, GetKeyboardLayout(thread));
        return count == 1 && !char.IsControl(buffer[0]) ? buffer[0] : '\0';
    }

    private static PixelRect ScreenBounds(FrameworkElement element)
    {
        Point first = element.PointToScreen(new(0, 0));
        Point last = element.PointToScreen(new(element.ActualWidth, element.ActualHeight));
        return PixelRect.FromLTRB((int)Math.Floor(Math.Min(first.X, last.X)), (int)Math.Floor(Math.Min(first.Y, last.Y)),
            (int)Math.Ceiling(Math.Max(first.X, last.X)), (int)Math.Ceiling(Math.Max(first.Y, last.Y)));
    }

    private sealed class Level
    {
        private readonly Window window;
        private readonly ScrollViewer scroll;
        private readonly DockPanel panel;
        private readonly DispatcherTimer scrollTimer = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(33) };
        private double scrollStep;
        private readonly SelectionPill pill = new();
        private readonly Grid rows = new();
        internal IReadOnlyList<MenuItemView> Items { get; }
        internal MenuItemView? Parent { get; }
        internal GlassSurface Surface { get; }
        internal MenuItemView? Selected { get; set; }
        internal bool KeyboardSelection { get; set; }
        internal int PageRows => Math.Max(1, (int)Math.Floor(scroll.ViewportHeight / 24));
        internal PixelRect Bounds { get; private set; }

        internal Level(IReadOnlyList<MenuEntry> entries, MenuItemView? parent, double maxHeight)
        {
            Parent = parent;
            var content = new StackPanel();
            var items = new List<MenuItemView>();
            bool icons = entries.Any(entry => entry.Icon is not null);
            bool submenus = entries.Any(entry => entry.HasSubmenu);
            foreach (var entry in entries)
            {
                if (entry.Kind == MenuKind.Separator)
                {
                    var line = new Border { Height = 1, Margin = new Thickness(6, 4, 6, 4), SnapsToDevicePixels = true };
                    line.SetResourceReference(Border.BackgroundProperty, "Separator");
                    content.Children.Add(line);
                }
                else if (entry.Kind == MenuKind.Header)
                {
                    var title = new TextBlock { Text = entry.Title, FontSize = 11, Height = 22,
                        Padding = new Thickness(6, 4, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                    title.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
                    content.Children.Add(title);
                }
                else
                {
                    var item = new MenuItemView(entry, icons, submenus);
                    items.Add(item);
                    content.Children.Add(item);
                }
            }
            Items = items;
            const double edgeAndPadding = 12;
            content.Measure(new Size(420 - edgeAndPadding, double.PositiveInfinity));
            double width = Math.Clamp(Math.Ceiling(content.DesiredSize.Width) + edgeAndPadding, 200, 420);
            double height = Math.Min(Math.Ceiling(content.DesiredSize.Height) + edgeAndPadding, maxHeight);
            var overlay = new Canvas { IsHitTestVisible = false };
            pill.SetResourceReference(Border.BackgroundProperty, "Selection.Menu");
            pill.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
            overlay.Children.Add(pill);
            rows.Children.Add(overlay);
            rows.Children.Add(content);
            scroll = new ScrollViewer { Content = rows, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scrollTimer.Tick += (_, _) => scroll.ScrollToVerticalOffset(scroll.VerticalOffset + scrollStep);
            panel = new DockPanel();
            if (content.DesiredSize.Height + edgeAndPadding > maxHeight)
            {
                ScrollBand(Dock.Top, "⌃", -4);
                ScrollBand(Dock.Bottom, "⌄", 4);
            }
            panel.Children.Add(scroll);
            Surface = new GlassSurface { Elevation = Elevation.Raised, CornerRadius = new CornerRadius(12), Padding = new Thickness(5), Child = panel };
            window = OverlayHost.Create("Dako Menu", false, width, height);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.UseLayoutRounding = true;
            window.Content = Surface;
            AutomationProperties.SetName(window, "Dako Menu");
            GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 12);

            void ScrollBand(Dock dock, string glyph, double step)
            {
                var indicator = new TextBlock { Height = 13, FontSize = 11, Text = glyph,
                    TextAlignment = TextAlignment.Center, Background = Brushes.Transparent };
                indicator.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
                DockPanel.SetDock(indicator, dock);
                indicator.MouseEnter += (_, _) => { scrollStep = step; scrollTimer.Start(); };
                indicator.MouseLeave += (_, _) => scrollTimer.Stop();
                indicator.PreviewMouseWheel += (_, e) =>
                {
                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta / 6d);
                    e.Handled = true;
                };
                panel.Children.Add(indicator);
            }
        }

        internal void Highlight(MenuItemView? item)
        {
            if (item is null) { pill.Move(Rect.Empty); return; }
            if (item.ActualWidth <= 0 || !rows.IsAncestorOf(item)) return;
            pill.Move(item.TransformToAncestor(rows).TransformBounds(new Rect(item.RenderSize)));
        }

        internal void PlaceAndShow(PixelRect reference, PixelRect area, double scale)
        {
            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            Position(scale);
            double actualScale = VisualTreeHelper.GetDpi(window).DpiScaleX;
            if (Math.Abs(actualScale - scale) > .01)
                Position(actualScale);
            if (ThemeEnvironment.Motion == MotionLevel.Full && !ThemeEnvironment.ContrastActive)
            {
                var motion = new ScaleTransform(1, 1);
                panel.RenderTransform = motion;
                panel.RenderTransformOrigin = new Point(
                    Math.Clamp((reference.Left - Bounds.Left) / (double)Math.Max(1, Bounds.Width), 0, 1),
                    reference.Top > Bounds.Top ? 1 : 0);
                var expand = SpringAnimation.Bake(Tokens.Settle, .96, 1);
                MotionEffects.Apply(motion, ScaleTransform.ScaleXProperty, expand);
                MotionEffects.Apply(motion, ScaleTransform.ScaleYProperty, expand);
            }
            MotionEffects.Enter(panel);
            window.Show();

            void Position(double monitorScale)
            {
                int width = (int)Math.Ceiling(window.Width * monitorScale);
                int height = (int)Math.Ceiling(window.Height * monitorScale);
                int overlap = (int)Math.Round(4 * monitorScale);
                int x = Parent is null ? reference.Left : reference.Right - overlap;
                if (Parent is not null && x + width > area.Right)
                    x = reference.Left - width + overlap;
                int y = Parent is null ? reference.Bottom + (int)Math.Round(3 * monitorScale) : reference.Top - overlap;
                if (Parent is null && y + height > area.Bottom && reference.Top - height >= area.Top)
                    y = reference.Top - height;
                x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
                y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height));
                Bounds = new(x, y, width, height);
                SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
            }
        }

        internal void Close()
        {
            scrollTimer.Stop();
            // The non-layered HWND owns the DWM backdrop independently of the WPF visuals.
            window.Close();
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint thread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] keyState, [Out] char[] buffer,
        int size, uint flags, IntPtr layout);
}
