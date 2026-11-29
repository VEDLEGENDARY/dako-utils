using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

[Flags]
internal enum IslandCompactActivity { None = 0, Timer = 1, Downloads = 2, Music = 4, Calendar = 8, KeepAwake = 16, Agents = 32 }

internal sealed class IslandActivityPicker : StackPanel
{
    internal const double SideInset = 24;
    private const double VerticalInset = 12;
    private const double ChoiceHeight = 32;
    private const double CombinationHeight = 24;
    private const double Gap = 6;
    private static readonly IslandCompactActivity[] Order = [IslandCompactActivity.Timer, IslandCompactActivity.Downloads,
        IslandCompactActivity.Agents, IslandCompactActivity.Calendar, IslandCompactActivity.Music, IslandCompactActivity.KeepAwake];
    private readonly Grid choices = new();
    private readonly Dictionary<IslandCompactActivity, (Border Fill, Button Button)> buttons = new();
    private readonly Button combine;
    private readonly Dictionary<(IslandCompactActivity Primary, IslandCompactActivity Companion), MenuItem> pairs = new();
    private readonly TextBlock combineLabel = new() { Foreground = Brushes.White };
    private readonly Border highlight = new() { Background = Brushes.White, CornerRadius = new CornerRadius(8), IsHitTestVisible = false };
    private readonly TranslateTransform translate = new();
    private IslandCompactActivity displayed;
    private int columns;
    private int rows;
    internal double BodyHeight => 2 * VerticalInset + rows * ChoiceHeight + (rows - 1) * Gap +
        (combine.Visibility == Visibility.Visible ? Gap + CombinationHeight : 0);

    internal IslandActivityPicker(Action<IslandCompactActivity> select, Action<IslandCompactActivity, IslandCompactActivity> selectPair,
        Action<bool> menuChanged)
    {
        Margin = new Thickness(SideInset, VerticalInset, SideInset, VerticalInset);
        Visibility = Visibility.Collapsed;
        foreach (var activity in Order)
        {
            var fill = new Border { CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(31, 255, 255, 255)) };
            choices.Children.Add(fill);
            buttons.Add(activity, (fill, Choice(activity, () => select(activity))));
        }
        highlight.RenderTransform = translate;
        choices.Children.Add(highlight);
        foreach (var activity in Order)
            choices.Children.Add(buttons[activity].Button);
        Children.Add(choices);

        combine = new Button
        {
            Height = CombinationHeight, Margin = new Thickness(0, Gap, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            FontSize = 11, FontWeight = FontWeights.Medium, Style = OverlayHost.ShellStyle("IslandDownloadFileButton"),
            Content = combineLabel
        };
        var menu = new ContextMenu { Placement = PlacementMode.Bottom, PlacementTarget = combine };
        var all = IslandCompactActivity.Timer | IslandCompactActivity.Downloads | IslandCompactActivity.Calendar |
            IslandCompactActivity.Music | IslandCompactActivity.Agents;
        foreach (var primary in Order)
        foreach (var partner in Order)
        {
            if ((Companions(primary, all, true) & partner) == 0)
                continue;
            var item = new MenuItem { IsCheckable = true };
            item.Click += (_, _) => selectPair(primary, partner);
            pairs.Add((primary, partner), item);
            menu.Items.Add(item);
        }
        menu.Opened += (_, _) => menuChanged(true);
        menu.Closed += (_, _) => menuChanged(false);
        combine.Click += (_, _) => menu.IsOpen = true;
        combine.ContextMenu = menu;
        Children.Add(combine);

    }

    internal static IslandCompactActivity First(IslandCompactActivity available) =>
        Order.FirstOrDefault(activity => (available & activity) != 0);

    internal static IEnumerable<IslandCompactActivity> Choices(IslandCompactActivity available) =>
        Order.Where(activity => (available & activity) != 0);

    internal static int Count(IslandCompactActivity available) =>
        System.Numerics.BitOperations.PopCount((uint)available);

    internal static IslandCompactActivity Companions(IslandCompactActivity primary, IslandCompactActivity available, bool running)
    {
        if ((available & primary) == 0)
            return IslandCompactActivity.None;
        return available & (primary switch
        {
            IslandCompactActivity.Timer => IslandCompactActivity.Downloads |
                (running ? IslandCompactActivity.Music | IslandCompactActivity.Calendar | IslandCompactActivity.Agents : IslandCompactActivity.None),
            IslandCompactActivity.Calendar => IslandCompactActivity.Downloads | IslandCompactActivity.Music | IslandCompactActivity.Agents,
            _ => IslandCompactActivity.None
        });
    }

    internal static string Title(IslandCompactActivity activity) => Text(activity switch
    {
        IslandCompactActivity.Timer => "IslandTimer",
        IslandCompactActivity.Downloads => "IslandDownloads",
        IslandCompactActivity.Calendar => "IslandCalendar",
        IslandCompactActivity.KeepAwake => "IslandKeepAwake",
        IslandCompactActivity.Agents => "IslandAgents",
        _ => "IslandNowPlaying"
    });

    private static Button Choice(IslandCompactActivity activity, Action select)
    {
        string mark = activity switch { IslandCompactActivity.Timer => "◷", IslandCompactActivity.Downloads => "↓",
            IslandCompactActivity.Calendar => "▦", IslandCompactActivity.KeepAwake => "☕︎", IslandCompactActivity.Agents => ">_", _ => "♫" };
        var name = Title(activity);
        var button = new Button
        {
            Content = new TextBlock { Text = mark + "  " + name, TextTrimming = TextTrimming.CharacterEllipsis },
            Height = ChoiceHeight, FontSize = 12, FontWeight = FontWeights.Medium,
            HorizontalContentAlignment = HorizontalAlignment.Center, Style = OverlayHost.ShellStyle("IslandActivityChoice")
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => select();
        return button;
    }

    internal void Update(IslandCompactActivity available, IslandCompactActivity selected, IslandCompactActivity companion,
        bool timerRunning)
    {
        bool changed = available != displayed;
        if (changed)
            PlaceChoices(available);
        bool paired = companion != IslandCompactActivity.None;
        int column = Grid.GetColumn(buttons[selected].Button);
        int previousColumn = Grid.GetColumn(highlight);
        int row = Grid.GetRow(buttons[selected].Button);
        int previousRow = Grid.GetRow(highlight);
        bool wasVisible = highlight.Visibility == Visibility.Visible && IsVisible;
        highlight.Visibility = paired ? Visibility.Collapsed : Visibility.Visible;
        if (changed || column != previousColumn || row != previousRow)
        {
            double previousX = translate.X;
            double previousY = translate.Y;
            Grid.SetColumn(highlight, column);
            Grid.SetRow(highlight, row);
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            if (!changed && !paired && wasVisible && SystemParameters.ClientAreaAnimation)
            {
                double stride = buttons[selected].Button.ActualWidth + Gap;
                Slide(TranslateTransform.XProperty, previousX + (previousColumn - column) / 2d * stride);
                Slide(TranslateTransform.YProperty, previousY + (previousRow - row) / 2d * (ChoiceHeight + Gap));
            }
        }

        string selectedStatus = Text("IslandTimerModeSelected");
        foreach (var activity in Order)
        {
            var button = buttons[activity].Button;
            bool chosen = !paired && activity == selected;
            button.Foreground = chosen ? Brushes.Black : Brushes.White;
            AutomationProperties.SetItemStatus(button, chosen ? selectedStatus : "");
        }

        bool hasPairs = false;
        foreach (var (pair, item) in pairs)
        {
            bool eligible = (Companions(pair.Primary, available, timerRunning) & pair.Companion) != 0;
            hasPairs |= eligible;
            item.Header = PairTitle(pair.Primary, pair.Companion);
            item.Visibility = eligible ? Visibility.Visible : Visibility.Collapsed;
            item.IsChecked = selected == pair.Primary && companion == pair.Companion;
        }
        combine.Visibility = hasPairs ? Visibility.Visible : Visibility.Collapsed;
        string combineTitle = paired ? PairTitle(selected, companion) : Text("IslandCombineActivities");
        combineLabel.Text = (paired ? "✓  " : "+  ") + combineTitle;
        combineLabel.Opacity = paired ? 1 : .75;
        AutomationProperties.SetName(combine, combineTitle);
        if (combine.Visibility == Visibility.Collapsed)
            CloseMenu();

    }

    private void Slide(DependencyProperty property, double distance) =>
        translate.BeginAnimation(property, IslandTiming.Smooth(distance, 0, .26));

    private static string PairTitle(IslandCompactActivity primary, IslandCompactActivity companion) => Title(primary) + " + " + Title(companion);

    private void PlaceChoices(IslandCompactActivity available)
    {
        displayed = available;
        columns = Math.Min(3, Count(available));
        rows = (Count(available) + columns - 1) / columns;
        choices.ColumnDefinitions.Clear();
        choices.RowDefinitions.Clear();
        for (int column = 0; column < 2 * columns - 1; column++)
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = column % 2 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(Gap) });
        for (int row = 0; row < 2 * rows - 1; row++)
            choices.RowDefinitions.Add(new RowDefinition { Height = new GridLength(row % 2 == 0 ? ChoiceHeight : Gap) });
        int index = 0;
        foreach (var activity in Order)
        {
            var (fill, button) = buttons[activity];
            bool visible = (available & activity) != 0;
            fill.Visibility = button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible)
                continue;
            Grid.SetColumn(fill, index % columns * 2);
            Grid.SetColumn(button, index % columns * 2);
            Grid.SetRow(fill, index / columns * 2);
            Grid.SetRow(button, index / columns * 2);
            index++;
        }
    }

    internal void CloseMenu() => combine.ContextMenu.IsOpen = false;

    internal double PreferredWidth()
    {
        var button = buttons[IslandCompactActivity.Timer].Button;
        var face = new Typeface(button.FontFamily, button.FontStyle, button.FontWeight, button.FontStretch);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double widest = Order.Where(activity => (displayed & activity) != 0)
            .Max(activity => new FormattedText(Title(activity), CultureInfo.CurrentUICulture,
                FlowDirection, face, 12, Brushes.White, dpi).WidthIncludingTrailingWhitespace);
        return columns * (widest + 48) + (columns - 1) * Gap + 2 * SideInset;
    }
}
