using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandSectionSearch : Border
{
    private readonly TextBox editor = new() { FontSize = 12, Foreground = Dako.ThemeInk.Island,
        CaretBrush = Dako.ThemeInk.Island, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        Padding = new Thickness(0), Width = 1, Opacity = 0, VerticalContentAlignment = VerticalAlignment.Center,
        Style = OverlayHost.ShellStyle("IslandSearchTextBox") };
    private readonly TextBlock prompt = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)),
        IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button clear;
    private readonly Image magnifier;
    private readonly Border icon;
    private readonly SolidColorBrush fill = new(Colors.Transparent);
    private bool hovered;
    private bool opened;
    internal bool IsComposing { get; private set; }
    internal event Action<string>? QueryChanged;
    internal event Action? FocusRequested;
    internal event Action? OpenResultRequested;
    internal event Action<Key, ModifierKeys>? NavigateResultsRequested;
    internal string Query { get => editor.Text; set => editor.Text = value; }
    private double availableWidth = double.PositiveInfinity;
    internal double AvailableWidth
    {
        get => availableWidth;
        set { availableWidth = value; UpdateField(); }
    }

    internal IslandSectionSearch()
    {
        Height = 28;
        ClipToBounds = true;
        CornerRadius = new CornerRadius(9);
        HorizontalAlignment = HorizontalAlignment.Left;
        var row = new DockPanel();
        magnifier = Magnifier();
        Background = fill;
        icon = new Border { Width = 28, Height = 28, Child = magnifier };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        clear = new Button { Content = ClearIcon(), Width = 16, Height = 16, Focusable = false,
            Margin = new Thickness(4, 0, 0, 0), Style = OverlayHost.ShellStyle("IslandPlainIconButton"),
            Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(clear, ShellStrings.Text("IslandSectionSearchClear"));
        clear.Click += (_, _) => { Query = string.Empty; FocusEditor(); };
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(clear);
        var field = new Grid { Margin = new Thickness(6, 0, 0, 0) };
        field.Children.Add(editor);
        field.Children.Add(prompt);
        row.Children.Add(field);
        Child = row;
        ToolTip = ShellStrings.Text("IslandSectionSearch");
        AutomationProperties.SetName(editor, ShellStrings.Text("IslandSectionSearch"));
        editor.TextChanged += (_, _) => { UpdateField(); QueryChanged?.Invoke(Query); };
        editor.SizeChanged += (_, _) => UpdatePrompt();
        TextCompositionManager.AddPreviewTextInputStartHandler(editor, (_, args) =>
            IsComposing = args.TextComposition.CompositionText.Length > 0 || args.Text.Length == 0);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(editor, (_, args) =>
            IsComposing = args.TextComposition.CompositionText.Length > 0 || args.Text.Length == 0);
        editor.PreviewTextInput += (_, _) => IsComposing = false;
        editor.LostKeyboardFocus += (_, _) => IsComposing = false;
        editor.PreviewKeyDown += (_, args) =>
        {
            if (IsComposing)
                return;
            var modifiers = Keyboard.Modifiers;
            if (args.Key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift)
            {
                NavigateResultsRequested?.Invoke(args.Key, modifiers);
                args.Handled = true;
                return;
            }
            if (modifiers != ModifierKeys.None)
                return;
            if (args.Key == Key.Enter) { OpenResultRequested?.Invoke(); args.Handled = true; }
            else if (args.Key is Key.Up or Key.Down || Query.Length == 0 && args.Key is Key.Left or Key.Right)
            { NavigateResultsRequested?.Invoke(args.Key, modifiers); args.Handled = true; }
            else if (args.Key == Key.Escape && Query.Length > 0) { Query = string.Empty; args.Handled = true; }
        };
        MouseEnter += (_, _) => { hovered = true; UpdateField(); };
        MouseLeave += (_, _) => { hovered = false; UpdateField(); };
        PreviewMouseLeftButtonDown += (_, _) => FocusRequested?.Invoke();
        icon.MouseLeftButtonDown += (_, args) => { FocusEditor(); args.Handled = true; };
        Unloaded += (_, _) => StopMotion();
        UpdateField();
    }

    internal void FocusEditor() => editor.Focus();

    internal void SetHighlightedResult(string? name) => AutomationProperties.SetHelpText(editor, name ?? string.Empty);

    internal void AppendText(string text)
    {
        FocusEditor();
        int start = editor.SelectionStart;
        editor.SelectedText = text;
        editor.CaretIndex = start + text.Length;
    }

    private void UpdateField()
    {
        bool expanded = hovered || Query.Length > 0;
        bool animate = opened != expanded && (Theme.Environment.Motion == Dako.Motion.MotionLevel.Full);
        if (!(Theme.Environment.Motion == Dako.Motion.MotionLevel.Full)) StopMotion();
        clear.Visibility = Query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var color = Color.FromArgb(expanded ? (byte)18 : (byte)0, 255, 255, 255);
        if (!Equals(fill.GetAnimationBaseValue(SolidColorBrush.ColorProperty), color))
        {
            Color current = fill.Color;
            fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
            fill.Color = color;
            if (animate)
                fill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(current, color, TimeSpan.FromSeconds(.15))
                {
                    EasingFunction = IslandTiming.EaseOut,
                    FillBehavior = FillBehavior.Stop
                });
        }
        Padding = new Thickness(0, 0, expanded ? 8 : 0, 0);
        ((Grid)editor.Parent).Margin = new Thickness(expanded ? 4 : 6, 0, 0, 0);
        Transition(icon, WidthProperty, expanded ? 22 : 28, animate);
        Transition(magnifier, OpacityProperty, expanded ? 1 : .55, animate);
        Transition(editor, OpacityProperty, expanded ? 1 : 0, animate);
        Transition(prompt, OpacityProperty, expanded ? 1 : 0, animate);
        Transition(editor, WidthProperty,
            expanded ? Math.Clamp(availableWidth - 22 - 4 - 8 - (Query.Length > 0 ? 20 : 0), 1, 150) : 1, animate);
        opened = expanded;
        UpdatePrompt();
    }

    private static void Transition(UIElement element, DependencyProperty property, double target, bool animate)
    {
        if (Equals(element.GetAnimationBaseValue(property), target)) return;
        double current = (double)element.GetValue(property);
        element.BeginAnimation(property, null);
        element.SetValue(property, target);
        if (animate && current != target)
            element.BeginAnimation(property, new DoubleAnimation(current, target, TimeSpan.FromSeconds(.15))
            {
                EasingFunction = IslandTiming.EaseOut,
                FillBehavior = FillBehavior.Stop
            });
    }

    private void StopMotion()
    {
        fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
        icon.BeginAnimation(WidthProperty, null);
        magnifier.BeginAnimation(OpacityProperty, null);
        editor.BeginAnimation(WidthProperty, null);
        editor.BeginAnimation(OpacityProperty, null);
        prompt.BeginAnimation(OpacityProperty, null);
    }

    private static Image ClearIcon()
    {
        var circle = new EllipseGeometry(new Point(6, 6), 6, 6);
        var cross = Dako.Icons.IconRegistry.SearchCloseMark
            .GetWidenedPathGeometry(new Pen(Dako.ThemeInk.Selected, 1.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        var cutout = new CombinedGeometry(GeometryCombineMode.Exclude, circle, cross);
        var drawing = new DrawingImage(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)), null, cutout));
        drawing.Freeze();
        return new Image { Source = drawing, Width = 12, Height = 12, IsHitTestVisible = false };
    }

    private void UpdatePrompt()
    {
        prompt.Visibility = Query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool Fits(string text) => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection,
            new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch), 12,
            Dako.ThemeInk.Island, VisualTreeHelper.GetDpi(this).PixelsPerDip).Width + 6 <= editor.ActualWidth;
        string full = ShellStrings.Text("IslandSectionSearch");
        string shortPrompt = ShellStrings.Text("IslandSearch");
        prompt.Text = Fits(full) ? full : Fits(shortPrompt) ? shortPrompt : string.Empty;
    }

    internal static Func<string, bool> CreateMatcher(string query)
    {
        var terms = WithoutFormatCharacters(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return _ => true;

        return title =>
        {
            var searchable = WithoutFormatCharacters(title);
            const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;
            return terms.All(term => CultureInfo.InvariantCulture.CompareInfo.IndexOf(searchable, term, options) >= 0);
        };
    }

    private static string WithoutFormatCharacters(string text)
    {
        if (text.All(character => character < '\u00AD')) return text;
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format)
                result.Append(rune);
        return result.ToString();
    }

    internal static Image Magnifier()
    {
        var drawing = new DrawingGroup();
        var pen = new Pen(Dako.ThemeInk.Island, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(4.7, 4.7), 3.6, 3.6)));
        drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.SearchHandleMark));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 12, Height = 12, IsHitTestVisible = false };
    }
}
