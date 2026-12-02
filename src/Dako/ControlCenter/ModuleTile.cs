using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Icons;
using Dako.Motion;

namespace Dako.ControlCenter;

internal sealed class ModuleTile : Button
{
    private readonly Border badge;
    private readonly TextBlock subtitle;
    private readonly FrameworkElement offIcon;
    private readonly FrameworkElement onIcon;
    private readonly IconMorph? morph;
    private readonly Icon baseSymbol;
    private readonly Icon? activeSymbol;
    private bool? activeState;
    private IDisposable? hold;
    private bool held;
    internal Action? ShowDetail { get; set; }

    internal ModuleTile(Icon icon, string title, string detail, Action action, Icon? activeSymbol = null)
    {
        baseSymbol = icon;
        this.activeSymbol = activeSymbol;
        if (activeSymbol.HasValue) morph = new IconMorph { Width = 20, Height = 20, Symbol = icon };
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
        Click += (_, _) =>
        {
            if (held) { held = false; return; }
            action();
        };
        PreviewMouseLeftButtonDown += (_, _) =>
        {
            held = false;
            if (ShowDetail is null) return;
            CancelHold();
            hold = UiScheduler.Current.After(Dispatcher, Tokens.Hold, () =>
            {
                hold = null;
                if (!IsPressed || !IsMouseOver || !IsVisible) return;
                held = true;
                ShowDetail?.Invoke();
            });
        };
        PreviewMouseLeftButtonUp += (_, _) => CancelHold();
        LostMouseCapture += (_, _) => CancelHold();
        MouseLeave += (_, _) => CancelHold();
        Unloaded += (_, _) => CancelHold();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Shift || ShowDetail is null) return;
            e.Handled = true;
            ShowDetail();
        };
        Update(detail);
    }

    private void CancelHold() { hold?.Dispose(); hold = null; }

    internal void Update(string detail, bool active = false)
    {
        subtitle.Text = detail;
        ToolTip = detail;
        AutomationProperties.SetHelpText(this, detail);
        if (activeState == active) return;
        activeState = active;
        if (morph is not null && activeSymbol is { } alternate)
        {
            morph.Symbol = active ? alternate : baseSymbol;
            morph.SetResourceReference(IconMorph.InkProperty, active ? "Accent.Text" : "Label.Primary");
            if (badge.Child is null) badge.Child = morph;
        }
        else badge.Child = active ? onIcon : offIcon;
        badge.SetResourceReference(StateSurface.FillProperty, active ? "Accent" : "Fill.Control");
    }
}
