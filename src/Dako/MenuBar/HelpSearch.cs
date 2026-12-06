using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Controls;
using Dako.Material;
using Dako.Menus;
using Dako.Icons;
using Forms = System.Windows.Forms;

namespace Dako.MenuBar;

internal sealed class HelpSearch : IDisposable
{
    private Window? current;
    internal bool IsOpen => current is not null;

    internal sealed record Match(string Path, MenuEntry Entry);
    private sealed record Result(Match Match, string Query)
    {
        public string Name => Match.Path;
    }

    internal static IEnumerable<Match> Flatten(IEnumerable<MenuEntry> entries, string prefix = "")
    {
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Title) || entry.Kind is MenuKind.Separator or MenuKind.Header)
                continue;
            string path = prefix.Length == 0 ? entry.Title : $"{prefix} › {entry.Title}";
            if (entry.HasSubmenu)
            {
                if (entry.Submenu is { } children)
                    foreach (var child in Flatten(children, path)) yield return child;
            }
            else if (entry.Invoke is not null)
                yield return new(path, entry);
        }
    }

    internal void Toggle(FrameworkElement anchor, IntPtr target, IReadOnlyList<MenuEntry> roots)
    {
        if (current is not null) { current.Close(); return; }
        if (!WindowService.IsApplicationWindow(target) || !anchor.IsVisible) return;
        uint process = WindowService.ProcessId(target);
        var matches = Flatten(roots).Where(match => match.Entry.Enabled).ToArray();
        var title = ShellStrings.Text("TopBarHelpSearch");
        var window = OverlayHost.Create(title, true, 374, 272);
        current = window;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 12);
        var search = new SearchField(ShellStrings.Text("HelpSearchMenuCommands"));
        DockPanel.SetDock(search, Dock.Top);
        search.Margin = new Thickness(0, 0, 0, 6);
        var list = new RichList<Result, Match>(row => row.Match, row =>
        {
            var view = new MenuCommandResult();
            view.SetMenu(row.Match.Path, row.Match.Entry.Shortcut, row.Query);
            return new RichRow(row.Match.Path, Icon.Menu, Custom: view);
        });
        var style = new Style(typeof(ListBoxItem), list.ItemContainerStyle);
        style.Setters.Add(new Setter(AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(Result.Name))));
        list.ItemContainerStyle = style;
        AutomationProperties.SetName(list, title);
        var body = new DockPanel();
        body.Children.Add(search);
        body.Children.Add(list);
        window.Content = new GlassSurface { CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Child = body };
        search.Editor.TextChanged += (_, _) => Filter();
        window.PreviewKeyDown += (_, keys) =>
        {
            switch (keys.Key)
            {
                case Key.Escape:
                    if (!search.ClearFirst()) window.Close();
                    break;
                case Key.Enter:
                    if (list.SelectedItem is Result result) Invoke(result.Match);
                    break;
                case Key.Up:
                case Key.Down:
                    int count = list.Items.Count;
                    if (count > 0)
                    {
                        list.SelectedIndex = (list.SelectedIndex + (keys.Key == Key.Up ? count - 1 : 1)) % count;
                        list.ScrollIntoView(list.SelectedItem);
                    }
                    break;
                default:
                    return;
            }
            keys.Handled = true;
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(list, source) is ListBoxItem { DataContext: Result result })
            {
                e.Handled = true;
                Invoke(result.Match);
            }
        };
        window.Closed += (_, _) => current = null;
        window.Deactivated += (_, _) => window.Dispatcher.BeginInvoke(() =>
        {
            if (current == window && !window.IsActive) window.Close();
        });
        window.ContentRendered += (_, _) => search.Editor.Focus();
        var point = anchor.PointToScreen(new Point(0, anchor.ActualHeight));
        var area = Forms.Screen.FromPoint(new((int)point.X, (int)point.Y)).WorkingArea;
        var scale = VisualTreeHelper.GetDpi(anchor).DpiScaleX;
        OverlayHost.Position(window, area, top: true, center: (int)(point.X + window.Width * scale / 2),
            gap: Math.Max(4, (int)(point.Y - area.Top + 4 * scale)));
        Filter();
        window.Show();

        void Filter()
        {
            string query = search.Editor.Text.Trim();
            list.Reconcile(matches.Where(match => match.Path.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                match.Entry.Shortcut?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true)
                .Select(match => new Result(match, query)).ToArray());
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        void Invoke(Match match)
        {
            window.Close();
            if (WindowService.ProcessId(target) == process &&
                (WindowService.Foreground == target || WindowService.RestoreForeground(target)) &&
                match.Entry.StillValid?.Invoke() != false)
                match.Entry.Invoke?.Invoke();
        }
    }

    internal void Close() => current?.Close();

    public void Dispose() => Close();
}
