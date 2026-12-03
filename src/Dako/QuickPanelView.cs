using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Controls;
using Dako.Material;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class QuickPanelView
{
    internal static Window Create(string title, System.Drawing.Point cursor, Func<AppSettings> read, Action<AppSettings> save,
        Func<ClipboardFeature?> history, IReadOnlyList<QuickAction> tools, Action<Window, QuickAction> execute)
    {
        var window = OverlayHost.Create(title, true, 560, 50);
        var screen = Forms.Screen.FromPoint(cursor);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SizeToContent = SizeToContent.Height;
        window.MaxHeight = 452;
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 20);

        var layout = new DockPanel { Margin = new Thickness(12) };
        window.Content = new GlassSurface { Child = layout };
        var search = new SearchField("Search Quick Panel") { Height = 50 };
        search.SetValue(TextElement.FontSizeProperty, 16d);
        AddTop(search);

        var modes = new SegmentedControl { Margin = new Thickness(0, 8, 0, 8) };
        AutomationProperties.SetName(modes, "Quick Panel category");
        modes.Items.Add("Launcher");
        modes.Items.Add("Clipboard");
        modes.SelectedIndex = 0;
        AddTop(modes);

        var pins = new StackPanel { Orientation = Orientation.Horizontal };
        var tileStrip = new ScrollViewer { Content = pins, Margin = new Thickness(0, 0, 0, 6),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AddTop(tileStrip);
        var status = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var pin = new Button { Style = OverlayHost.ShellStyle("ShellButton"),
            Padding = new Thickness(8, 4, 8, 4), Content = "Pin as Favorite" };
        DockPanel.SetDock(pin, Dock.Right);
        status.Children.Add(pin);
        var count = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        count.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
        status.Children.Add(count);
        AddTop(status);

        var list = new ListBox { DisplayMemberPath = nameof(QuickAction.Title), Style = OverlayHost.ShellStyle("ShellList") };
        AutomationProperties.SetName(list, "Quick Panel results");
        layout.Children.Add(list);

        bool IsLauncher() => modes.SelectedIndex == 0;

        void AddTop(UIElement element)
        {
            DockPanel.SetDock(element, Dock.Top);
            layout.Children.Add(element);
        }

        void Update()
        {
            string query = search.Editor.Text.Trim();
            var settings = read();
            var previous = list.SelectedItem as QuickAction;
            var launcher = IsLauncher();
            var actions = tools.Concat(settings.CommandShortcuts.Select(item =>
                new QuickAction(item.Name, item.Open, item.Target, QuickCategory.Shortcuts)));
            var matches = launcher
                ? QuickToolsFeature.OrderFavorites(actions, settings.QuickPanelFavorites)
                    .Where(item => QuickToolsFeature.Matches(item, QuickCategory.All, query)).Take(60).ToArray()
                : (history()?.Matches(query) ?? []).Take(60).Select(item =>
                    new QuickAction(item.Preview, async () =>
                    {
                        if (history() is not { } clipboard) return;
                        try { await clipboard.CopyAsync(item); }
                        catch (Exception error) { DakoDialogs.Show(error.Message, Program.AppName); }
                    }, Category: QuickCategory.Clipboard)).ToArray();
            list.ItemsSource = matches;
            list.SelectedItem = previous is not null && matches.Contains(previous) ? previous : matches.FirstOrDefault();
            count.Text = QuickToolsFeature.ResultCount(matches.Length);
            pin.Visibility = launcher ? Visibility.Visible : Visibility.Collapsed;

            pins.Children.Clear();
            if (launcher && query.Length == 0)
                foreach (var action in QuickToolsFeature.OrderFavorites(actions, settings.QuickPanelFavorites)
                    .Where(item => settings.QuickPanelFavorites.Contains(item.Label)).Take(6))
                    pins.Children.Add(Favorite(action));
            tileStrip.Visibility = pins.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdatePin();
        }

        Button Favorite(QuickAction item)
        {
            var tile = new Button
            {
                Width = 76, Height = 76, Margin = new Thickness(0, 0, 6, 0), ToolTip = item.Label,
                Style = OverlayHost.ShellStyle("QuickTile"), Padding = new Thickness(4)
            };
            var body = new StackPanel { Width = 66 };
            body.Children.Add(new CommandResultIcon { DataContext = item, Margin = new Thickness(0, 0, 0, 3) });
            body.Children.Add(new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, FontSize = 11, MaxHeight = 30 });
            tile.Content = body;
            AutomationProperties.SetName(tile, item.Label);
            tile.Click += (_, _) => execute(window, item);
            return tile;
        }

        void UpdatePin()
        {
            pin.IsEnabled = IsLauncher() && list.SelectedItem is QuickAction;
            pin.Content = list.SelectedItem is QuickAction item && read().QuickPanelFavorites.Contains(item.Label)
                ? "Remove from Favorites" : "Pin as Favorite";
        }

        pin.Click += (_, _) =>
        {
            if (!IsLauncher() || list.SelectedItem is not QuickAction item) return;
            var settings = read();
            var favorites = new List<string>(settings.QuickPanelFavorites);
            if (!favorites.Remove(item.Label)) favorites.Add(item.Label);
            save(settings with { QuickPanelFavorites = favorites });
            Update();
        };
        list.SelectionChanged += (_, _) => UpdatePin();
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject element &&
                ItemsControl.ContainerFromElement(list, element) is ListBoxItem { Content: QuickAction item })
                execute(window, item);
        };
        search.Editor.TextChanged += (_, _) => Update();
        modes.SelectionChanged += (_, _) => Update();
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (!search.ClearFirst()) window.Close();
            }
            else if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
            {
                search.Editor.Focus();
                search.Editor.SelectAll();
            }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
                Keyboard.FocusedElement is not Button && list.SelectedItem is QuickAction action)
                execute(window, action);
            else if (e.Key is Key.Up or Key.Down && list.Items.Count > 0 &&
                (search.Editor.IsKeyboardFocused || list.IsKeyboardFocusWithin))
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.Items.Count - 1);
                list.ScrollIntoView(list.SelectedItem);
            }
            else return;
            e.Handled = true;
        };
        window.SourceInitialized += (_, _) => Place(center: false);
        window.Loaded += (_, _) =>
        {
            Place(center: true);
            search.Editor.Focus();
        };
        Update();
        return window;

        void Place(bool center)
        {
            var work = screen.WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(window);
            window.Width = Math.Min(560, Math.Max(1, work.Width / dpi.DpiScaleX - 32));
            window.MaxHeight = Math.Min(452, Math.Max(50, work.Height / dpi.DpiScaleY - 32));
            int height = center ? (int)Math.Round(window.ActualHeight * dpi.DpiScaleY) : 0;
            OverlayHost.Position(window, work, true, gap: Math.Max(0, (work.Height - height) / 2));
        }
    }
}
