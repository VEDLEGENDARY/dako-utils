using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;
using System.Windows.Shell;
using System.Windows.Threading;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;

namespace Dako;

internal sealed class SettingsFrame : DockPanel
{
    internal TabControl? Tabs { get; private set; }

    internal SettingsFrame(Window window)
    {
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 32, GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness
        });
        GlassHost.Apply(window, GlassKind.Mica);
        window.SetResourceReference(Window.ForegroundProperty, "Label.Primary");
        var caption = new DockPanel { Height = 32, Background = Brushes.Transparent };
        DockPanel.SetDock(caption, Dock.Top);
        Children.Add(caption);
        Add("\uE8BB", "Close", () => SystemCommands.CloseWindow(window));
        var maximize = Add("\uE922", "Maximize", () =>
        {
            if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
            else SystemCommands.MaximizeWindow(window);
        });
        Add("\uE921", "Minimize", () => SystemCommands.MinimizeWindow(window));
        window.StateChanged += (_, _) =>
        {
            bool restored = window.WindowState != WindowState.Maximized;
            maximize.Content = restored ? "\uE922" : "\uE923";
            maximize.ToolTip = ShellStrings.Text(restored ? "WindowCaptionMaximize" : "WindowCaptionRestore");
            AutomationProperties.SetName(maximize, (string)maximize.ToolTip);
        };
        caption.Children.Add(new TextBlock { Text = window.Title, Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis });

        Button Add(string glyph, string name, Action action)
        {
            var button = new Button { Content = glyph, Style = OverlayHost.ShellStyle("SettingsCaption"), ToolTip = ShellStrings.Text("WindowCaption" + name), Tag = name };
            AutomationProperties.SetName(button, (string)button.ToolTip);
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            DockPanel.SetDock(button, Dock.Right);
            button.Click += (_, _) => action();
            caption.Children.Add(button);
            return button;
        }
    }

    internal void ShowTabs(TabControl tabs)
    {
        if (Tabs is not null) Children.Remove(Tabs);
        Tabs = tabs;
        tabs.Style = OverlayHost.ShellStyle("SettingsNavigation");
        tabs.Margin = new Thickness(14, 8, 14, 12);
        var search = new SearchField(ShellStrings.Text("SearchSettings"));
        var matches = new ListBox { MaxHeight = 270, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        var searchArea = new StackPanel();
        searchArea.Children.Add(search);
        searchArea.Children.Add(matches);
        tabs.Tag = searchArea;
        IEnumerable<(TabItem Tab, FrameworkElement Row, string Label)>? index = null;
        TrackSidebar(tabs);
        search.Editor.TextChanged += (_, _) =>
        {
            string query = search.Editor.Text.Trim();
            matches.Items.Clear();
            if (query.Length == 0) { matches.Visibility = Visibility.Collapsed; return; }

            index ??= tabs.Items.OfType<TabItem>().SelectMany(tab =>
                Index((FrameworkElement)tab.Content).Select(row => (tab, row.Row, row.Label))).ToArray();
            foreach (var match in index.Where(item => CultureInfo.CurrentCulture.CompareInfo.IndexOf(item.Label + " " + SettingsSchema.Keywords(item.Row), query,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).DistinctBy(item => (item.Tab, item.Label)).Take(24))
            {
                var label = new TextBlock { Text = match.Label, TextTrimming = TextTrimming.CharacterEllipsis };
                var hit = new ListBoxItem { Content = label, ToolTip = match.Label };
                label.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = hit });
                hit.Selected += (_, _) =>
                {
                    tabs.SelectedItem = match.Tab;
                    tabs.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                    {
                        match.Row.BringIntoView();
                        Highlight(match.Row);
                    });
                };
                matches.Items.Add(hit);
            }
            matches.Visibility = matches.HasItems ? Visibility.Visible : Visibility.Collapsed;
        };
        search.Editor.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Down || !matches.HasItems) return;
            matches.SelectedIndex = 0;
            if (matches.Items[0] is ListBoxItem first) first.Focus();
            args.Handled = true;
        };
        Children.Add(tabs);
    }

    private static void TrackSidebar(TabControl tabs)
    {
        SelectionAdorner? outline = null;
        AdornerLayer? layer = null;
        tabs.Loaded += (_, _) =>
        {
            layer = AdornerLayer.GetAdornerLayer(tabs);
            if (layer is null) return;
            outline = new SelectionAdorner(tabs);
            layer.Add(outline);
            tabs.LayoutUpdated += Reposition;
            Reposition(null, EventArgs.Empty);
        };
        tabs.Unloaded += (_, _) =>
        {
            tabs.LayoutUpdated -= Reposition;
            if (outline is not null) layer?.Remove(outline);
            outline = null;
            layer = null;
        };
        tabs.SelectionChanged += (_, e) => { if (e.OriginalSource == tabs) Reposition(null, EventArgs.Empty); };

        void Reposition(object? sender, EventArgs e)
        {
            if (outline is null) return;
            if (tabs.SelectedItem is not TabItem item || !tabs.IsAncestorOf(item) || item.ActualHeight <= 0)
            {
                outline.Indicator.Move(Rect.Empty);
                return;
            }
            outline.Indicator.Move(item.TransformToAncestor(tabs).TransformBounds(new Rect(item.RenderSize)));
        }
    }

    internal static void Decorate(TabControl tabs)
    {
        var styles = new (Icon Icon, string Tint)[]
        {
            (Icon.Settings, "Settings.BadgeGeneral"), (Icon.Apps, "Settings.BadgeFeatures"),
            (Icon.Focus, "Settings.BadgePermissions"), (Icon.Keyboard, "Settings.BadgeShortcuts")
        };
        for (int i = 0; i < styles.Length && i < tabs.Items.Count; i++)
            if (tabs.Items[i] is TabItem { Header: string label } tab)
                SetHeader(tab, label, styles[i].Icon, styles[i].Tint);
    }

    internal static TabItem Page(string label, Icon icon, string tint, FrameworkElement content)
    {
        var tab = new TabItem { Content = content };
        SetHeader(tab, label, icon, tint);
        return tab;
    }

    private static void SetHeader(TabItem tab, string label, Icon icon, string tint)
    {
        var glyph = new Border { Width = 22, Height = 22,
            Margin = new Thickness(0, 0, 8, 0), Child = IconRegistry.Create(icon, 15, "Icon.OnColor") };
        glyph.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        glyph.SetResourceReference(Border.BackgroundProperty, tint);
        glyph.SetResourceReference(Border.BorderBrushProperty, "Focus.Stroke");
        glyph.Loaded += (_, _) =>
        {
            ApplyBadgePalette();
            Theme.Environment.Changed += ApplyBadgePalette;
        };
        glyph.Unloaded += (_, _) => Theme.Environment.Changed -= ApplyBadgePalette;
        var header = new DockPanel();
        DockPanel.SetDock(glyph, Dock.Left);
        header.Children.Add(glyph);
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = tab });
        header.Children.Add(text);
        tab.Header = header;
        tab.ToolTip = label;
        AutomationProperties.SetName(tab, label);

        void ApplyBadgePalette()
        {
            if (Theme.Environment.HighContrast)
            {
                glyph.SetResourceReference(Border.BackgroundProperty, SystemColors.WindowBrushKey);
                glyph.SetResourceReference(Border.BorderThicknessProperty, "Focus.Thickness");
            }
            else
            {
                glyph.SetResourceReference(Border.BackgroundProperty, tint);
                glyph.BorderThickness = new Thickness();
            }
        }
    }

    private static IEnumerable<(FrameworkElement Row, string Label)> Index(FrameworkElement root)
    {
        string? own = root switch
        {
            TextBlock text => text.Text,
            PopUpButton { Label: string label } => label,
            ContentControl { Content: string label } => label,
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(own)) yield return (root, own);
        if (root is ComboBox or ListBox) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>())
            foreach (var hit in Index(child))
                yield return hit;
    }

    private static void Highlight(FrameworkElement row)
    {
        var layer = AdornerLayer.GetAdornerLayer(row);
        if (layer is null) return;
        var highlight = new RowHighlight(row) { IsHitTestVisible = false };
        layer.Add(highlight);
        if (Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive)
        {
            layer.Remove(highlight);
            return;
        }
        var fade = Tokens.Fade(.35, 0, Tokens.PanelFade);
        fade.Completed += (_, _) => layer.Remove(highlight);
        MotionEffects.Apply(highlight, OpacityProperty, fade);
    }

    private sealed class RowHighlight(FrameworkElement row) : Adorner(row)
    {
        protected override void OnRender(DrawingContext drawingContext)
        {
            var rect = new Rect(AdornedElement.RenderSize);
            drawingContext.DrawRoundedRectangle((Brush)FindResource("Accent"), null, rect, 5, 5);
        }
    }
}
