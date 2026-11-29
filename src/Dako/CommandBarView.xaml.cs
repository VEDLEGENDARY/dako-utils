using System;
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
    private System.Drawing.Point lastHoverPosition;
    internal QuickCategory Category { get; private set; }
    internal event Action? FilterChanged;
    internal event Action<QuickAction>? Chosen;

    internal CommandBarView(bool compact)
    {
        InitializeComponent();
        this.compact = compact;
        foreach (var category in Enum.GetValues<QuickCategory>())
        {
            var chip = new RadioButton { Content = category.ToString(), Tag = category, Style = (Style)Resources["Chip"] };
            chip.IsChecked = category == QuickCategory.All;
            chip.Checked += (_, _) => SelectCategory(chip);
            Chips.Children.Add(chip);
        }
        Search.TextChanged += (_, _) => FilterChanged?.Invoke();
        Clear.Click += (_, _) => { Search.Clear(); Search.Focus(); };
        Results.PreviewMouseMove += (_, mouse) =>
        {
            if (mouse.LeftButton != MouseButtonState.Released || HitRow(mouse.OriginalSource) is not { } item)
                return;
            var position = Forms.Cursor.Position;
            if (position == lastHoverPosition)
                return;
            lastHoverPosition = position;
            Results.SelectedItem = item;
        };
        Results.PreviewMouseLeftButtonDown += (_, mouse) => pressed = HitRow(mouse.OriginalSource);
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
        Loaded += (_, _) => Search.Focus();
    }

    private QuickAction? HitRow(object source) => source is DependencyObject element &&
        ItemsControl.ContainerFromElement(Results, element) is ListBoxItem { Content: QuickAction item } ? item : null;

    private bool Collapsed => compact && !peeking && Category == QuickCategory.All && string.IsNullOrWhiteSpace(Search.Text);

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
        if (Math.Abs(to - from) > 0.5 && SystemParameters.ClientAreaAnimation)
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
        else if (e.Key == Key.L && modifiers == ModifierKeys.Control)
        {
            Search.Focus();
            Search.SelectAll();
        }
        else if (e.Key is Key.Left or Key.Right && modifiers == ModifierKeys.None &&
            Categories.IsVisible && string.IsNullOrWhiteSpace(Search.Text))
        {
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
        else if (e.Key == Key.Enter && Results.IsKeyboardFocusWithin && Results.SelectedItem is QuickAction selected)
            Chosen?.Invoke(selected);
        else return;
        e.Handled = true;
    }

    internal void Present(Window window, System.Drawing.Point cursor)
    {
        lastHoverPosition = cursor;
        var screen = Forms.Screen.FromPoint(cursor);
        window.Content = this;
        window.Width = 560;
        window.SizeToContent = SizeToContent.Height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        bool placing = false;
        void Place()
        {
            if (placing) return;
            placing = true;
            try
            {
                var work = screen.WorkingArea;
                var dpi = VisualTreeHelper.GetDpi(window);
                window.MaxHeight = Math.Max(50, work.Height / dpi.DpiScaleY - 32);
                window.Width = Math.Min(560, Math.Max(1, work.Width / dpi.DpiScaleX - 32));
                int inset = (int)Math.Round(16 * dpi.DpiScaleY);
                int height = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);
                int gap = Math.Max(inset, Math.Min((int)Math.Round(work.Height * 0.28), work.Height - height - inset));
                OverlayHost.Position(window, work, true, gap: gap);
            }
            finally { placing = false; }
        }
        window.SourceInitialized += (_, _) => Place();
        window.SizeChanged += (_, _) => Place();
        window.Loaded += (_, _) => Place();
        window.Deactivated += (_, _) => { if (window.IsVisible) window.Close(); };
        window.Show();
        window.Activate();
    }
}
