using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Icons;
using Dako.Motion;
using static Dako.ShellStrings;

namespace Dako.Controls;

internal sealed class TaskProgress : StackPanel
{
    private readonly TaskPhaseLabel phase = new();
    private readonly IconMorph mark = new() { Width = 16, Height = 16, Symbol = Icon.Gauge };
    private readonly RollingText estimate = new(fontSize: 10, lineHeight: 15, announceChanges: false) { Visibility = Visibility.Collapsed };
    private readonly ProgressBar bar = new() { Height = 4, Margin = new Thickness(0, 4, 0, 0), Maximum = 1 };
    private readonly Button cancel;
    private readonly SpringDriver progress;
    private Action? requestCancel;
    private bool active, determinate;
    private long started;
    private double target;

    internal TaskProgress(bool showBar = true, string cancelKey = "SystemMenuCancel")
    {
        Margin = new Thickness(0, 4, 0, 4);
        Visibility = Visibility.Collapsed;
        var header = new DockPanel();
        mark.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
        mark.Margin = new Thickness(0, 0, 7, 0);
        cancel = (Button)SettingsSchema.Command(Text(cancelKey), Cancel);
        DockPanel.SetDock(cancel, Dock.Right);
        header.Children.Add(cancel);
        DockPanel.SetDock(estimate, Dock.Right);
        header.Children.Add(estimate);
        header.Children.Add(mark);
        header.Children.Add(phase);
        Children.Add(header);
        if (showBar) Children.Add(bar);
        bar.SetResourceReference(FrameworkElement.StyleProperty, "Surface.Progress");
        AutomationProperties.SetLiveSetting(phase, AutomationLiveSetting.Polite);
        progress = new SpringDriver(0, Tokens.Glide, value => bar.Value = Math.Clamp(value, 0, 1), .005);
        IsVisibleChanged += (_, _) => RefreshActivity();
        Loaded += (_, _) => { Theme.Environment.Changed += RefreshActivity; RefreshActivity(); };
        Unloaded += (_, _) =>
        {
            Theme.Environment.Changed -= RefreshActivity;
            bar.IsIndeterminate = false;
            progress.SnapTo(target);
        };
    }

    private void Cancel()
    {
        var callback = requestCancel;
        if (callback is null || !cancel.IsEnabled) return;
        cancel.IsEnabled = false;
        callback();
    }

    internal void Begin(string label, Action? cancelAction = null, bool hasFraction = false)
    {
        active = true;
        determinate = hasFraction;
        target = 0;
        started = Stopwatch.GetTimestamp();
        requestCancel = cancelAction;
        cancel.IsEnabled = cancelAction is not null;
        cancel.Visibility = cancelAction is null ? Visibility.Collapsed : Visibility.Visible;
        estimate.Visibility = Visibility.Collapsed;
        mark.Symbol = Icon.Gauge;
        Visibility = Visibility.Visible;
        progress.SnapTo(0);
        SetPhase(label);
        RefreshActivity();
    }

    internal void SetPhase(string label)
    {
        if (phase.Value == label) return;
        phase.Show(label);
        AccessibilityAnnouncements.Live(phase);
    }

    internal void Report(double fraction)
    {
        if (!active || !determinate) return;
        target = Math.Clamp(fraction, 0, 1);
        if (IsVisible && IsLoaded && Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive) progress.To(target);
        else progress.SnapTo(target);
        double seconds = target > 0 ? Stopwatch.GetElapsedTime(started).TotalSeconds * (1 - target) / target : 0;
        if (seconds > 0 && target is > 0 and < 1)
        {
            var time = TimeSpan.FromSeconds(Math.Min(seconds, 24 * 60 * 60));
            estimate.Update(time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss"), countsDown: true);
            AutomationProperties.SetName(estimate, string.Format(Text("TaskProgressEstimate"), estimate.Text));
            estimate.Visibility = Visibility.Visible;
        }
        else estimate.Visibility = Visibility.Collapsed;
    }

    internal void Complete(string label)
    {
        target = 1;
        progress.SnapTo(1);
        active = false;
        requestCancel = null;
        cancel.Visibility = estimate.Visibility = Visibility.Collapsed;
        mark.Symbol = Icon.Check;
        SetPhase(label);
        RefreshActivity();
    }

    internal void Reset()
    {
        active = false;
        requestCancel = null;
        target = 0;
        progress.SnapTo(0);
        Visibility = Visibility.Collapsed;
        RefreshActivity();
    }

    private void RefreshActivity()
    {
        bar.IsIndeterminate = active && !determinate && bar.Parent is not null && IsLoaded && IsVisible &&
            Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive;
        if (!IsVisible || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
            progress.SnapTo(target);
    }
}

internal sealed class TaskPhaseLabel : Grid
{
    private readonly TextBlock previous = UtilityUi.Text(string.Empty, 10);
    private readonly TextBlock current = UtilityUi.Text(string.Empty, 10);
    private readonly TranslateTransform exit = new(), enter = new();
    private readonly SpringDriver roll;
    private int direction;
    internal string Value => current.Text;

    internal TaskPhaseLabel()
    {
        ClipToBounds = true;
        previous.RenderTransform = exit;
        current.RenderTransform = enter;
        previous.Opacity = 0;
        Children.Add(previous);
        Children.Add(current);
        roll = new SpringDriver(1, Tokens.Glide, Position, calmFade: true);
        IsVisibleChanged += (_, _) => { if (!IsVisible) roll.SnapTo(1); };
        Unloaded += (_, _) => roll.SnapTo(1);
    }

    internal void Show(string text)
    {
        if (current.Text == text) return;
        previous.Text = current.Text;
        current.Text = text;
        direction = Theme.Environment.Motion == MotionLevel.Full ? 1 : 0;
        if (previous.Text.Length == 0 || !IsLoaded || !IsVisible || Theme.Environment.ContrastActive ||
            Theme.Environment.Motion == MotionLevel.Off)
        {
            roll.SnapTo(1);
            return;
        }
        roll.SnapTo(0);
        roll.To(1);
    }

    private void Position(double amount)
    {
        double progress = Math.Clamp(amount, 0, 1);
        double distance = direction * ActualHeight;
        exit.Y = -progress * distance;
        enter.Y = (1 - progress) * distance;
        previous.Opacity = 1 - progress;
        current.Opacity = progress;
        if (progress >= 1) previous.Text = string.Empty;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new PhasePeer(this);

    private sealed class PhasePeer(TaskPhaseLabel owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => owner.Value;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override System.Collections.Generic.List<AutomationPeer>? GetChildrenCore() => null;
    }
}
