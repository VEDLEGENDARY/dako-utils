using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Icons;

namespace Dako.ControlCenter;

internal sealed class ModuleTile : Button
{
    private readonly Border badge;
    private readonly TextBlock subtitle;
    private readonly FrameworkElement offIcon;
    private readonly FrameworkElement onIcon;
    private bool? activeState;

    internal ModuleTile(Icon icon, string title, string detail, Action action)
    {
        Style = OverlayHost.ShellStyle("ShellButton");
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        Padding = new Thickness(4);
        MinHeight = 50;
        Background = Brushes.Transparent;
        BorderBrush = Brushes.Transparent;

        offIcon = IconRegistry.Create(icon, 20);
        onIcon = IconRegistry.Create(icon, 20, "Accent.Text");
        badge = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        subtitle = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        text.Children.Add(subtitle);
        var row = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        row.Children.Add(text);
        Content = row;
        AutomationProperties.SetName(this, title);
        Click += (_, _) => action();
        Update(detail);
    }

    internal void Update(string detail, bool active = false)
    {
        subtitle.Text = detail;
        ToolTip = detail;
        AutomationProperties.SetHelpText(this, detail);
        if (activeState == active) return;
        activeState = active;
        badge.Child = active ? onIcon : offIcon;
        badge.SetResourceReference(Border.BackgroundProperty, active ? "Accent" : "Fill.Control");
    }
}
