using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Dako.Icons;
using Dako.Menus;

namespace Dako.Controls;

internal sealed class PopUpButton : Button
{
    private MenuHost? menu;
    private Func<IReadOnlyList<MenuEntry>>? menuEntries;
    private InputHookService? menuInput;

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(object), typeof(PopUpButton));

    public object? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public PopUpButton()
    {
        Style = ControlTheme.Get("PopUpButtonStyle");
        var layout = new DockPanel { LastChildFill = true };
        var chevrons = new ContentPresenter
        {
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        DockPanel.SetDock(chevrons, Dock.Right);
        layout.Children.Add(chevrons);
        var label = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center, RecognizesAccessKey = true };
        label.SetBinding(ContentPresenter.ContentProperty, new Binding(nameof(Label)) { Source = this });
        layout.Children.Add(label);
        Content = layout;
        IsEnabledChanged += (_, _) => UpdateIcon();
        UpdateIcon();
        Unloaded += (_, _) => menu?.Close();

        void UpdateIcon() => chevrons.Content = IconRegistry.Create(Icon.ChevronUpDown, 12,
            IsEnabled ? "Label.Secondary" : "Label.Disabled");
    }

    internal void SetMenu(Func<IReadOnlyList<MenuEntry>> entries, InputHookService? input = null)
    {
        menu?.Close();
        menuEntries = entries;
        menuInput = input;
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (menuEntries is null) return;
        menu ??= new MenuHost();
        if (menu.IsOpen)
            menu.Close();
        else
            menu.Show(this, menuEntries(), menuInput, keyboard: IsKeyboardFocused);
    }
}
