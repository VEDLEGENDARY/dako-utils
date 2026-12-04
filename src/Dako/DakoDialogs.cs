using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Controls;
using Dako.Material;
using Dako.Motion;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako;

internal static class DakoDialogs
{
    private static readonly HashSet<Window> owners = [];
    private static Window? unowned;
    private static Window? toast;
    private static IDisposable? expiry;
    internal static Func<Window?>? ToastAnchor { get; set; }

    internal static void Show(string message, string title) => Toast(null, message, title);
    internal static void Show(Window owner, string message, string title) => Toast(owner, message, title);
    internal static void Info(string message, string title) => _ = Sheet(null, message, title, confirm: false);

    internal static Task<bool> Confirm(Window? owner, string message, string title) =>
        Sheet(owner, message, title, confirm: true);

    private static Task<bool> Sheet(Window? requested, string message, string title, bool confirm)
    {
        var app = Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted) return Task.FromResult(false);
        if (!app.Dispatcher.CheckAccess())
            return app.Dispatcher.InvokeAsync(() => Sheet(requested, message, title, confirm)).Task.Unwrap();

        var owner = requested?.IsVisible == true ? requested : app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        if (owner is null ? unowned is not null : !owners.Add(owner)) return Task.FromResult(false);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = OverlayHost.Create(title, true, 400, 120);
        if (owner is null) unowned = dialog;
        dialog.Owner = owner;
        dialog.WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        dialog.SizeToContent = SizeToContent.Height;
        dialog.MaxHeight = Math.Max(160, SystemParameters.WorkArea.Height - 40);
        GlassHost.Apply(dialog, GlassKind.Acrylic, CornerTier.Region);
        var body = new StackPanel { Margin = new Thickness(16) };
        var heading = UtilityUi.Text(title, 17);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        body.Children.Add(heading);
        var text = UtilityUi.Text(message);
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        body.Children.Add(new ScrollViewer { Content = text, MaxHeight = Math.Max(70, dialog.MaxHeight - 140),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bool accepted = false;
        var cancel = UtilityUi.Button(Text(confirm ? "SystemMenuCancel" : "WindowCaptionClose"), dialog.Close);
        cancel.IsDefault = true;
        buttons.Children.Add(cancel);
        if (confirm) buttons.Children.Add(UtilityUi.Button(Text("DialogContinue"), () => { accepted = true; dialog.Close(); }));
        body.Children.Add(buttons);
        dialog.Content = new GlassSurface { Child = body };
        AccessibilityAnnouncements.OnFirstRender(dialog, text);
        AutomationProperties.SetName(dialog, title);
        bool enabled = owner?.IsEnabled ?? false;
        if (owner is not null) owner.IsEnabled = false;
        dialog.Closed += (_, _) =>
        {
            if (owner is null) unowned = null;
            else
            {
                owners.Remove(owner);
                owner.IsEnabled = enabled;
                if (owner.IsVisible) owner.Activate();
            }
            completion.TrySetResult(accepted);
        };
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.Close();
        };
        dialog.Loaded += (_, _) => { MotionEffects.Enter(body); cancel.Focus(); };
        try { dialog.Show(); }
        catch
        {
            if (owner is not null) { owners.Remove(owner); owner.IsEnabled = enabled; }
            else unowned = null;
            throw;
        }
        return completion.Task;
    }

    private static void Toast(Window? owner, string message, string title)
    {
        var app = Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.InvokeAsync(() => Toast(owner, message, title));
            return;
        }

        expiry?.Dispose();
        toast?.Close();
        var notice = OverlayHost.Create(title, false, 340, 86);
        notice.WindowStartupLocation = WindowStartupLocation.Manual;
        notice.SizeToContent = SizeToContent.Height;
        GlassHost.Apply(notice, GlassKind.Acrylic, CornerTier.Region);
        OverlayHost.ExcludeFromCapture(notice);
        var content = new StackPanel();
        content.Children.Add(UtilityUi.Text(title, 15));
        var reading = UtilityUi.Text(message);
        AutomationProperties.SetLiveSetting(reading, AutomationLiveSetting.Polite);
        content.Children.Add(reading);
        notice.Content = new GlassSurface { Child = content, Padding = new Thickness(10) };
        AccessibilityAnnouncements.OnFirstRender(notice, reading);
        AutomationProperties.SetName(notice, title + " " + message);
        Window? anchor = ToastAnchor?.Invoke();
        bool island = anchor is { IsVisible: true, ShowActivated: false };
        if (anchor is not { IsVisible: true }) anchor = owner;
        var area = anchor is { IsVisible: true }
            ? Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(anchor).Handle).WorkingArea
            : Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        notice.Loaded += (_, _) =>
        {
            OverlayHost.Position(notice, area, island, island ? null : area.Right - 185, island ? 64 : 44);
            MotionEffects.Enter(content);
        };
        toast = notice;
        notice.Show();
        expiry = UiScheduler.Current.After(notice.Dispatcher, Tokens.ToastHold, () =>
        {
            if (toast != notice) return;
            toast = null;
            notice.Close();
        });
    }
}
