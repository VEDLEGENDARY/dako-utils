using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace Dako;

internal static class UtilityUi
{
    internal static TextBlock Text(string value, double size = 12)
    {
        var label = new TextBlock
        {
            Text = value, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 3), FontWeight = size >= 16 ? FontWeights.SemiBold : FontWeights.Normal
        };
        label.SetResourceReference(FrameworkElement.StyleProperty, size switch
        {
            < 12 => "Type.Caption", < 15 => "Type.Body", < 20 => "Type.Title", < 27 => "Type.Header", _ => "Type.Display"
        });
        return label;
    }

    internal static Button Button(string label, Action select)
    {
        var button = new Button { Content = label, Margin = new Thickness(2) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "ShellButton");
        button.SetResourceReference(FrameworkElement.MinHeightProperty, "Control.Standard");
        button.Click += (_, _) =>
        {
            try { select(); }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                MessageBox.Show(error.Message, Program.AppName);
            }
        };
        return button;
    }

    internal static Window Show(Window? current, string title, double width, double height, Func<Window, FrameworkElement> content,
        Action<Window?> set, bool chrome = true, bool showInTaskbar = false)
    {
        if (current is not null)
        {
            current.Activate();
            return current;
        }
        var window = OverlayHost.Create(title, true, width, chrome ? height + 42 : height, showInTaskbar: showInTaskbar);
        if (chrome)
            Dako.Material.GlassHost.Apply(window, Dako.Material.GlassKind.Mica);
        return Present(window, content, set, chrome ? UtilityFrame : null);
    }

    internal static Window ShowDocument(string title, double width, double height, Func<Window, FrameworkElement> content,
        Action<Window?> set, bool useBackdrop = true)
    {
        var window = new Window
        {
            Title = title,
            Width = width,
            Height = height + 42,
            MinWidth = 440,
            MinHeight = 340,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize
        };
        window.SetResourceReference(Window.ForegroundProperty, "Label.Primary");
        window.SetResourceReference(Window.BackgroundProperty, "ShellWindow");
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 34,
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness
        });
        Dako.Material.GlassHost.Apply(window, useBackdrop ? Dako.Material.GlassKind.Mica : Dako.Material.GlassKind.None);
        return Present(window, content, set, DocumentFrame);
    }

    private static Window Present(Window window, Func<Window, FrameworkElement> content, Action<Window?> set,
        Func<Window, FrameworkElement, FrameworkElement>? frame)
    {
        window.UseLayoutRounding = true;
        ApplyTheme(window.Resources);
        set(window);
        window.Closed += (_, _) => set(null);
        window.PreviewKeyDown += (_, keys) =>
        {
            if (keys.Key == Key.Escape)
                window.Close();
        };
        var body = content(window);
        window.Content = frame?.Invoke(window, body) ?? body;
        window.Show();
        window.Activate();
        return window;
    }

    internal static void ApplyTheme(ResourceDictionary resources)
    {
        resources[typeof(TextBlock)] = OverlayHost.ShellStyle("ShellText");
        resources[typeof(TextBox)] = OverlayHost.ShellStyle("ShellSearch");
        resources[typeof(ComboBox)] = OverlayHost.ShellStyle("ShellCombo");
        resources[typeof(ListBox)] = OverlayHost.ShellStyle("ShellList");
        resources[typeof(Button)] = OverlayHost.ShellStyle("ShellButton");
        resources[typeof(CheckBox)] = OverlayHost.ShellStyle("ShellCheck");
        resources[typeof(TabControl)] = OverlayHost.ShellStyle("ShellTabs");
    }

    private static Border UtilityFrame(Window window, FrameworkElement body)
    {
        var layout = new DockPanel();
        var header = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(15, 6, 11, 3), Height = 32 };
        var close = Button("×", window.Close);
        close.ToolTip = "Close (Esc)";
        System.Windows.Automation.AutomationProperties.SetName(close, "Close " + window.Title);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock { Text = window.Title, FontWeight = FontWeights.SemiBold, FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        header.MouseLeftButtonDown += (_, args) =>
        {
            if (!close.IsMouseOver && args.ButtonState == MouseButtonState.Pressed)
                window.DragMove();
        };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(body);
        var surface = new Border { Child = layout, CornerRadius = new CornerRadius(17) };
        surface.SetResourceReference(Border.BackgroundProperty, "ShellSurface");
        surface.SetResourceReference(Border.BorderBrushProperty, "ShellBorder");
        surface.SetResourceReference(Border.BorderThicknessProperty, "Glass.BorderThickness");
        return surface;
    }

    private static DockPanel DocumentFrame(Window window, FrameworkElement body)
    {
        var layout = new DockPanel();
        var header = new DockPanel { Height = 42, Margin = new Thickness(12, 0, 12, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Left);
        header.Children.Add(buttons);
        Add("\uE8BB", "Close", Color.FromRgb(91, 41, 55), () => SystemCommands.CloseWindow(window));
        Add("\uE921", "Minimize", Color.FromRgb(82, 64, 37), () => SystemCommands.MinimizeWindow(window));
        var zoom = Add("\uE922", "Maximize", Color.FromRgb(36, 69, 66), () =>
        {
            if (window.WindowState == WindowState.Maximized)
                SystemCommands.RestoreWindow(window);
            else
                SystemCommands.MaximizeWindow(window);
        });
        window.StateChanged += (_, _) =>
        {
            bool maximized = window.WindowState == WindowState.Maximized;
            zoom.Content = maximized ? "\uE923" : "\uE922";
            zoom.ToolTip = maximized ? "Restore" : "Maximize";
            AutomationProperties.SetName(zoom, (string)zoom.ToolTip);
        };
        header.Children.Add(new TextBlock { Text = window.Title, Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(body);
        return layout;

        Button Add(string glyph, string label, Color color, Action run)
        {
            var button = Button(glyph, run);
            button.Style = OverlayHost.ShellStyle("DocumentCaptionButton");
            button.Background = new SolidColorBrush(color);
            if (SystemParameters.HighContrast)
            {
                button.SetResourceReference(Control.BackgroundProperty, SystemColors.ControlBrushKey);
                button.SetResourceReference(Control.ForegroundProperty, SystemColors.ControlTextBrushKey);
            }
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            buttons.Children.Add(button);
            return button;
        }
    }

    internal static void ShellOpen(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(value) { UseShellExecute = true });
    }

    internal static StackPanel ToggleDetails(Panel parent, CheckBox toggle)
    {
        var group = new StackPanel();
        group.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(CheckBox.IsChecked))
        {
            Source = toggle,
            Converter = new BooleanToVisibilityConverter()
        });
        parent.Children.Add(group);
        return group;
    }

    internal static CheckBox Toggle(string text, bool value, Action<bool> change)
    {
        var control = new Dako.Controls.Toggle { Content = text, IsChecked = value };
        AutomationProperties.SetName(control, text);
        control.Click += (_, _) => change(control.IsChecked == true);
        return control;
    }
}
