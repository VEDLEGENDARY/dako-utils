using System;
using System.Collections.Generic;
using Dako.Motion;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

namespace Dako;

internal partial class CommandBarView : UserControl
{
    private static readonly DependencyProperty ChipOffsetProperty = DependencyProperty.Register(
        "ChipOffset", typeof(double), typeof(CommandBarView), new PropertyMetadata(0d,
            (view, value) => ((CommandBarView)view).ChipScroll.ScrollToHorizontalOffset((double)value.NewValue)));
    private readonly bool compact;
    private bool peeking;
    private QuickAction? pressed;
    private readonly HashSet<QuickAction> pendingEntrance = new();
    private bool firstResults = true;
    private System.Drawing.Point lastHoverPosition;
    internal QuickCategory Category { get; private set; }
    internal event Action? FilterChanged;
    internal event Action<QuickAction>? Chosen;

    internal CommandBarView(bool compact)
    {
        InitializeComponent();
        this.compact = compact;

        Search.TextChanged += (_, _) => FilterChanged?.Invoke();
        Clear.Click += (_, _) => { Search.Clear(); Search.Focus(); };

        Results.SelectionChanged += (_, _) => { UpdateAppActions(); UpdatePill(); };
        Loaded += (_, _) => Results.LayoutUpdated += ResultsLayout;
        Unloaded += (_, _) => Results.LayoutUpdated -= ResultsLayout;
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.VerticalChange != 0) UpdatePill(snap: true);
        }));
        OpenApp.Click += (_, _) =>
        {
            if (Results.SelectedItem is QuickAction item) Chosen?.Invoke(item);
        };
        RevealApp.Click += (_, _) =>
        {
            if (SelectedShortcut() is { } item)
                Chosen?.Invoke(item with { Run = () =>
                {
                    if (!IslandDownloads.TryReveal(item.Search))
                        throw new IOException(ShellStrings.Text("CommandRevealFailed"));
                } });
        };
        ElevateApp.Click += (_, _) => RunElevated();
        Results.PreviewMouseMove += (_, mouse) =>
        {
            if (mouse.LeftButton != MouseButtonState.Released || HitRow(mouse.OriginalSource) is not { } item)
                return;
            var position = Forms.Cursor.Position;
            var dpi = VisualTreeHelper.GetDpi(Results);
            var x = (position.X - lastHoverPosition.X) / dpi.DpiScaleX;
            var y = (position.Y - lastHoverPosition.Y) / dpi.DpiScaleY;
            if (x * x + y * y <= 4)
                return;
            lastHoverPosition = position;
            Results.SelectedItem = item;
        };
        Results.PreviewMouseLeftButtonDown += (_, mouse) => pressed = HitRow(mouse.OriginalSource);
        Results.PreviewMouseRightButtonUp += (_, mouse) =>
        {
            if (HitRow(mouse.OriginalSource) is not { } item)
                return;
            Results.SelectedItem = item;
            ShowResultActions(item);
            mouse.Handled = true;
        };
        Results.PreviewMouseLeftButtonUp += (_, mouse) =>
        {
            var item = pressed;
            pressed = null;
            if (item is not null && ReferenceEquals(item, HitRow(mouse.OriginalSource)))
            {
                mouse.Handled = true;
                Chosen?.Invoke(item);
            }
        };
        Loaded += (_, _) =>
        {
            Search.Focus();
            Dispatcher.InvokeAsync(InitializeCategories, System.Windows.Threading.DispatcherPriority.Background);
        };
    }

    private void InitializeCategories()
    {
        if (!IsVisible || Chips.Children.Count != 0) return;
        foreach (var category in Enum.GetValues<QuickCategory>())
        {
            var chip = new RadioButton { Content = ShellStrings.Text("CommandCategory" + category), Tag = category,
                Style = (Style)Resources["Chip"], IsChecked = category == Category };
            chip.Checked += (_, _) => SelectCategory(chip);
            Chips.Children.Add(chip);
        }
        var hints = CommandBarChrome.Hints();
        DockPanel.SetDock(hints, Dock.Right);
        FooterLine.Children.Insert(0, hints);
    }

    private QuickAction? HitRow(object source) => source is DependencyObject element &&
        ItemsControl.ContainerFromElement(Results, element) is ListBoxItem { Content: QuickAction item } ? item : null;

    private bool Collapsed => compact && !peeking && Category == QuickCategory.All && string.IsNullOrWhiteSpace(Search.Text);

    private void ShowResultActions(QuickAction item)
    {
        var anchor = Results.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
        var menu = new SurfaceContextMenu { PlacementTarget = anchor ?? (FrameworkElement)Results, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var open = new MenuItem { Header = ShellStrings.Text("CommandOpenResult") };
        open.Click += (_, _) => Chosen?.Invoke(item);
        menu.Items.Add(open);
        if (SelectedShortcut() is not null)
        {
            var reveal = new MenuItem { Header = ShellStrings.Text("CommandRevealResult") };
            reveal.Click += (_, _) => RevealApp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            menu.Items.Add(reveal);
        }
        menu.IsOpen = true;
    }

    internal void ShowCount(int count)
    {
        Hints.Visibility = Collapsed ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = Search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Categories.Visibility = !Collapsed && (string.IsNullOrWhiteSpace(Search.Text) || Category != QuickCategory.All)
            ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = count > 0 && !Collapsed ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = Collapsed ? Visibility.Collapsed : Visibility.Visible;
        Count.Text = QuickToolsFeature.ResultCount(count);
        UpdateAppActions();
    }

    private QuickAction? SelectedShortcut() => Results.SelectedItem is QuickAction { Category: QuickCategory.Apps } item &&
        Path.IsPathRooted(item.Search) && File.Exists(item.Search) ? item : null;

    private void UpdateAppActions()
    {
        AppActions.Visibility = !Collapsed && Results.SelectedItem is QuickAction { Category: QuickCategory.Apps }
            ? Visibility.Visible : Visibility.Collapsed;
        bool hasShortcut = SelectedShortcut() is not null;
        RevealApp.Visibility = ElevateApp.Visibility = hasShortcut ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RunElevated()
    {
        if (SelectedShortcut() is not { } item) return;
        Chosen?.Invoke(item with { Run = () =>
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(item.Search) { Verb = "runas", UseShellExecute = true });
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223) { }
        } });
    }

    private void SelectCategory(RadioButton chip)
    {
        Category = (QuickCategory)chip.Tag;
        FilterChanged?.Invoke();
        Search.Focus();
        ChipScroll.UpdateLayout();
        var left = chip.TranslatePoint(new Point(), ChipScroll).X;
        double from = ChipScroll.HorizontalOffset;
        double to = Math.Clamp(from + (left < 0 ? left : Math.Max(0, left + chip.ActualWidth - ChipScroll.ViewportWidth)),
            0, ChipScroll.ScrollableWidth);
        BeginAnimation(ChipOffsetProperty, null);
        SetValue(ChipOffsetProperty, to);
        if (Math.Abs(to - from) > 0.5 && (Theme.Environment.Motion == Dako.Motion.MotionLevel.Full))
        {
            var motion = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(120), FillBehavior = FillBehavior.Stop };
            motion.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120)),
                new KeySpline(0, 0, 0.58, 1)));
            BeginAnimation(ChipOffsetProperty, motion);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.ImeProcessed) return;
        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.Escape && modifiers == ModifierKeys.None)
        {
            if (Search.Text.Length > 0) Search.Clear();
            else if (Category != QuickCategory.All) ((RadioButton)Chips.Children[0]).IsChecked = true;
            else if (peeking) { peeking = false; FilterChanged?.Invoke(); }
            else Window.GetWindow(this)?.Close();
        }
        else if ((e.Key == Key.Apps || e.Key == Key.F10 && modifiers == ModifierKeys.Shift) &&
            Results.SelectedItem is QuickAction active)
            ShowResultActions(active);
        else if (e.Key == Key.L && modifiers == ModifierKeys.Control)
        {
            Search.Focus();
            Search.SelectAll();
        }
        else if (e.Key == Key.C && modifiers == ModifierKeys.Control &&
                 (!Search.IsKeyboardFocusWithin || Search.SelectionLength == 0) &&
                 Results.SelectedItem is QuickAction { Category: QuickCategory.Calculations } calculation)
        {
            try { Clipboard.SetText(calculation.Label); }
            catch (ExternalException error) { SettingsStore.Log(error); }
        }
        else if (e.Key == Key.Enter && modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
                 SelectedShortcut() is not null)
            RunElevated();
        else if (e.Key is Key.Left or Key.Right && modifiers == ModifierKeys.None &&
            Categories.IsVisible && string.IsNullOrWhiteSpace(Search.Text))
        {
            InitializeCategories();
            if (Chips.Children.Count == 0) return;
            int offset = e.Key == Key.Left ? -1 : 1;
            int index = ((int)Category + offset + Chips.Children.Count) % Chips.Children.Count;
            ((RadioButton)Chips.Children[index]).IsChecked = true;
        }
        else if ((e.Key is Key.Down or Key.Up && modifiers == ModifierKeys.None) ||
            (e.Key is Key.N or Key.P && modifiers == ModifierKeys.Control))
        {
            bool down = e.Key is Key.Down or Key.N;
            if (Collapsed && down) { peeking = true; FilterChanged?.Invoke(); }
            else if (!Collapsed && Results.Items.Count > 0)
            {
                int count = Results.Items.Count;
                Results.SelectedIndex = (Results.SelectedIndex + (down ? 1 : -1) + count) % count;
                Results.ScrollIntoView(Results.SelectedItem);
            }
        }
        else if (e.Key == Key.Enter && modifiers == ModifierKeys.None && Search.IsKeyboardFocusWithin)
        {
            if (!Collapsed && Results.SelectedItem is QuickAction action) Chosen?.Invoke(action);
        }
        else if (e.Key == Key.Enter && modifiers == ModifierKeys.None && Results.IsKeyboardFocusWithin &&
                 Results.SelectedItem is QuickAction selected)
            Chosen?.Invoke(selected);
        else return;
        e.Handled = true;
    }

    internal void QueueRowEntrance(QuickAction item)
    {
        if (Theme.Environment.Motion != MotionLevel.Off) pendingEntrance.Add(item);
    }

    internal void AnimateRowExit(QuickAction item)
    {
        pendingEntrance.Remove(item);
        if (!IsLoaded || !Results.IsVisible || Theme.Environment.Motion == MotionLevel.Off ||
            Theme.Environment.ContrastActive || Results.ItemContainerGenerator.ContainerFromItem(item) is not Control row) return;
        var bounds = row.TransformToAncestor(ResultArea).TransformBounds(new Rect(row.RenderSize));
        if (!bounds.IntersectsWith(new Rect(ResultArea.RenderSize))) return;
        var ghost = new TextBlock { Text = item.Title, TextTrimming = TextTrimming.CharacterEllipsis,
            Width = Math.Max(0, bounds.Width - 22), Margin = new Thickness(4) };
        ghost.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        Canvas.SetLeft(ghost, bounds.X + 15);
        Canvas.SetTop(ghost, bounds.Y);
        ResultExits.Children.Add(ghost);
        var fade = Tokens.Fade(1, 0);
        fade.Completed += (_, _) => ResultExits.Children.Remove(ghost);
        MotionEffects.Apply(ghost, OpacityProperty, fade);
    }

    private void ResultsLayout(object? sender, EventArgs e)
    {
        UpdatePill();
        if (!Results.IsVisible || pendingEntrance.Count == 0) return;
        int stagger = 0;
        foreach (var item in pendingEntrance)
            if (Results.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
                MotionEffects.Enter(row, firstResults ? stagger++ : 0);
        pendingEntrance.Clear();
        firstResults = false;
    }

    private void UpdatePill(bool snap = false)
    {
        if (!Results.IsVisible || Results.SelectedItem is not { } selected ||
            Results.ItemContainerGenerator.ContainerFromItem(selected) is not ListBoxItem row ||
            row.ActualWidth <= 0 || !ResultArea.IsAncestorOf(row))
        {
            ResultPill.Move(Rect.Empty);
            return;
        }
        var bounds = row.TransformToAncestor(ResultArea).TransformBounds(new Rect(row.RenderSize));
        ResultPill.Move(bounds.IntersectsWith(new Rect(ResultArea.RenderSize)) ? bounds : Rect.Empty, snap);
    }

    internal (double ShowMs, double ActivateMs) Present(Window window, System.Drawing.Point cursor, IntPtr target, Rect? summonOrigin = null)
    {
        lastHoverPosition = cursor;
        var screen = WindowService.IsApplicationWindow(target) ? Forms.Screen.FromHandle(target) : Forms.Screen.FromPoint(cursor);
        return CommandBarChrome.Present(window, this, screen, summonOrigin);
    }
}
