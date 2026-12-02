using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Menus;
using Dako.Motion;
using static Dako.ShellStrings;

namespace Dako.MenuPanel;

internal sealed record TrayPanelPage(string Key, string Title, Icon Icon, Func<FrameworkElement> Build);
internal sealed record TrayPanelCard(string Key, string Title, Icon Icon, Func<FrameworkElement>? Build);

internal sealed class TrayPanelView : Grid
{
    private readonly SegmentedControl navigation = new();
    private readonly ContentPresenter page = new();
    private readonly Button settingsButton;
    private readonly TranslateTransform offset = new();

    internal TrayPanelView(IReadOnlyList<TrayPanelPage> pages, string? selected, Action<string> select,
        IDictionary<string, double> offsets, Action showSettings, Action quit)
    {
        RenderTransform = offset;
        var panel = new DockPanel();
        var headline = new DockPanel { Margin = new Thickness(3, 0, 0, 9) };
        settingsButton = IconButton(Text("Settings"), Icon.Settings, showSettings);
        var quitButton = IconButton(Text("Quit"), Icon.Power, quit);
        DockPanel.SetDock(quitButton, Dock.Right);
        DockPanel.SetDock(settingsButton, Dock.Right);
        headline.Children.Add(quitButton);
        headline.Children.Add(settingsButton);
        var name = new TextBlock { Text = Program.AppName, FontWeight = FontWeights.SemiBold,
            FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        headline.Children.Add(name);
        DockPanel.SetDock(headline, Dock.Top);
        panel.Children.Add(headline);
        var built = new Dictionary<string, ScrollViewer>(StringComparer.Ordinal);
        foreach (var entry in pages)
        {
            var tab = new ListBoxItem { ToolTip = entry.Title };
            tab.Content = IconRegistry.Create(entry.Icon, 15, foregroundSource: tab);
            AutomationProperties.SetName(tab, entry.Title);
            navigation.Items.Add(tab);
        }
        navigation.Margin = new Thickness(0, 0, 0, 9);
        navigation.Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        DockPanel.SetDock(navigation, Dock.Top);
        panel.Children.Add(navigation);
        panel.Children.Add(page);

        int activeIndex = -1;
        navigation.SelectionChanged += (_, args) =>
        {
            if (args.OriginalSource != navigation || navigation.SelectedIndex < 0) return;
            var entry = pages[navigation.SelectedIndex];
            select(entry.Key);
            if (!built.TryGetValue(entry.Key, out var scroll))
            {
                scroll = new ScrollViewer
                {
                    Content = entry.Build(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Style = OverlayHost.ShellStyle("IslandScrollViewer")
                };
                built.Add(entry.Key, scroll);
                scroll.Loaded += (_, _) =>
                {
                    if (offsets.TryGetValue(entry.Key, out double saved))
                        scroll.ScrollToVerticalOffset(saved);
                };
                scroll.ScrollChanged += (_, change) =>
                {
                    if (change.OriginalSource == scroll && scroll.IsVisible && change.VerticalChange != 0)
                        offsets[entry.Key] = change.VerticalOffset;
                };
            }
            var before = activeIndex;
            activeIndex = navigation.SelectedIndex;
            page.Content = scroll;
            if (before < 0 || before == activeIndex) return;
            MotionEffects.Enter(page);
            if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
            {
                var slide = new TranslateTransform();
                page.RenderTransform = slide;
                MotionEffects.Apply(slide, TranslateTransform.XProperty,
                    SpringAnimation.Bake(Tokens.Settle, activeIndex > before ? 18 : -18, 0));
            }
        };
        int index = Array.FindIndex(pages.ToArray(), entry => entry.Key == selected);
        navigation.SelectedIndex = Math.Max(0, index);
        Children.Add(new GlassSurface { CornerRadius = new CornerRadius(20), Padding = new Thickness(11), Child = panel });
    }

    internal void FocusSelection()
    {
        if (navigation.Visibility == Visibility.Visible &&
            navigation.ItemContainerGenerator.ContainerFromIndex(navigation.SelectedIndex) is ListBoxItem item)
            item.Focus();
        else
            settingsButton.Focus();
    }

    internal void AnimateIn()
    {
        MotionEffects.Enter(this);
        if (Theme.Environment.Motion == MotionLevel.Full)
            MotionEffects.Apply(offset, TranslateTransform.YProperty, SpringAnimation.Bake(Tokens.Settle, 8, 0));
    }

    internal static Button IconButton(string label, Icon icon, Action invoke, double size = 28)
    {
        var button = new Button
        {
            Style = ControlTheme.Get("SmallIconButtonStyle"), Width = size, Height = size, ToolTip = label,
            Content = IconRegistry.Create(icon, 15)
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => invoke();
        return button;
    }

    internal static FrameworkElement OrderedCards(IReadOnlyList<TrayPanelCard> cards, string? savedOrder,
        InputHookService input, Action<string> save)
    {
        var catalog = cards.ToDictionary(card => card.Key, StringComparer.Ordinal);
        var order = (savedOrder?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [])
            .Where(catalog.ContainsKey).Concat(cards.Select(card => card.Key)).Distinct(StringComparer.Ordinal).ToArray();
        var available = order.Where(key => catalog[key].Build is not null).ToArray();
        var body = new StackPanel();
        if (available.Length > 1)
        {
            var label = Text("TrayReorderCards");
            var reorder = new PopUpButton { Label = label, Margin = new Thickness(0, 0, 0, 8) };
            reorder.SetResourceReference(HeightProperty, "Control.Standard");
            AutomationProperties.SetName(reorder, label);
            reorder.SetMenu(() => available.Select((key, index) => new MenuEntry(catalog[key].Title,
                Submenu:
                [
                    new(Text("TrayMoveEarlier"), Enabled: index > 0, Invoke: () => Move(index, -1)),
                    new(Text("TrayMoveLater"), Enabled: index < available.Length - 1, Invoke: () => Move(index, 1))
                ])).ToArray(), input);
            body.Children.Add(reorder);
        }

        foreach (string key in available)
        {
            var card = catalog[key];
            if (card.Build is { } build)
                body.Children.Add(Section(card.Title, card.Icon, build()));
        }
        return body;

        void Move(int index, int direction)
        {
            int from = Array.IndexOf(order, available[index]);
            int to = Array.IndexOf(order, available[index + direction]);
            (order[from], order[to]) = (order[to], order[from]);
            save(string.Join(',', order));
        }
    }

    internal static Card Section(string title, Icon icon, FrameworkElement content)
    {
        var layout = new StackPanel();
        var heading = new DockPanel();
        var glyph = IconRegistry.Create(icon);
        glyph.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(glyph, Dock.Left);
        heading.Children.Add(glyph);
        var chevron = IconRegistry.Create(Icon.ChevronRight, 12, "Label.Secondary");
        var rotation = new RotateTransform(90);
        chevron.RenderTransformOrigin = new Point(.5, .5);
        chevron.RenderTransform = rotation;
        DockPanel.SetDock(chevron, Dock.Right);
        heading.Children.Add(chevron);
        var label = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        heading.Children.Add(label);
        var header = new SectionHeader
        {
            Style = ControlTheme.Get("SmallIconButtonStyle"), Content = heading,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        header.SetResourceReference(MinHeightProperty, "Control.Standard");
        AutomationProperties.SetName(header, title);
        layout.Children.Add(header);
        var body = new Border { Margin = new Thickness(4, 6, 4, 4), Child = content, RenderTransformOrigin = new Point(.5, 0) };
        var scale = new ScaleTransform();
        body.RenderTransform = scale;
        var driver = new SpringDriver(1, Tokens.Settle, value => scale.ScaleY = value, .001);
        body.Unloaded += (_, _) => driver.Dispose();
        header.ExpansionChanged += expand =>
        {
            body.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            rotation.Angle = expand ? 90 : 0;
            driver.SnapTo(expand && (Theme.Environment.Motion == Dako.Motion.MotionLevel.Full) ? .96 : 1);
            if (expand) driver.To(1);
        };
        layout.Children.Add(body);
        return new Card { Child = layout, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8) };
    }

    private sealed class SectionHeader : Button
    {
        private bool expanded = true;
        internal event Action<bool>? ExpansionChanged;

        protected override void OnClick()
        {
            SetExpanded(!expanded);
            base.OnClick();
        }

        private void SetExpanded(bool next)
        {
            if (expanded == next) return;
            expanded = next;
            ExpansionChanged?.Invoke(next);
            if (UIElementAutomationPeer.FromElement(this) is SectionHeaderPeer peer)
                peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                    State(!next), State(next));
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new SectionHeaderPeer(this);

        private static ExpandCollapseState State(bool value) =>
            value ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        private sealed class SectionHeaderPeer(SectionHeader owner) : ButtonAutomationPeer(owner), IExpandCollapseProvider
        {
            public override object GetPattern(PatternInterface pattern) =>
                pattern == PatternInterface.ExpandCollapse ? this : base.GetPattern(pattern);

            public ExpandCollapseState ExpandCollapseState => State(owner.expanded);
            public void Expand() => SetState(true);
            public void Collapse() => SetState(false);

            private void SetState(bool expand)
            {
                if (!IsEnabled()) throw new ElementNotEnabledException();
                owner.SetExpanded(expand);
            }
        }
    }
}
