using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dako;

internal sealed class CleaningModeFeature(InputHookService hooks) : IOpenableFeature
{
    internal const string Id = "cleaning-mode";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private Window? overlay;
    private IDisposable? block;
    private TextBlock? status;
    private Session? session;

    internal sealed class Session(long ends, IEnumerable<int> heldBefore)
    {
        private readonly HashSet<int> heldBeforeSession = new(heldBefore);
        private readonly HashSet<int> blockedKeys = [];
        internal long Ends { get; } = ends;

        internal bool FilterKey(InputHookService.InputEvent key, long now, Action requestEnd)
        {
            if ((key.Flags & 0x10) != 0 || now >= Ends)
                return false;
            if ((key.Flags & 0x80) != 0)
            {
                if (heldBeforeSession.Remove(key.Code) || !blockedKeys.Remove(key.Code))
                    return false;
                if (key.Code == 0x1B)
                    requestEnd();
            }
            else if (!heldBeforeSession.Contains(key.Code))
                blockedKeys.Add(key.Code);
            return true;
        }
    }

    public void Start() => timer.Tick += Tick;
    public void Dispose()
    {
        End();
        timer.Tick -= Tick;
    }
    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityCleaningModeOpenCleaningMode"), Open);

    public void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeatureCleaningMode"), 380, 175, owner =>
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("FeatureCleaningMode"), 17));
        panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityCleaningModePauseKeyboardAndMouseInput")));
        var durations = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var seconds in new[] { 10, 20, 30, 60 })
            durations.Children.Add(UtilityUi.Button(string.Format(Dako.ShellStrings.Text("UtilityCleaningModeStartSeconds"), seconds), () => Begin(owner, seconds)));
        panel.Children.Add(durations);
        owner.Closed += (_, _) => End();
        return panel;
    }, result => overlay = result);

    private void Begin(Window window, int seconds)
    {
        if (block is not null)
            return;
        var current = new Session(Environment.TickCount64 + seconds * 1000L,
            Enumerable.Range(1, 254).Where(InputInjection.Held));
        block = hooks.Subscribe(key => current.FilterKey(key, Environment.TickCount64, RequestEnd),
            mouse => (mouse.Flags & 1) == 0 && Environment.TickCount64 < current.Ends, priority: true);
        session = current;
        status = UtilityUi.Text(string.Empty, 18);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        window.Background = Dako.ThemeInk.Plate;
        window.Content = status;
        timer.Start();
        Tick(this, EventArgs.Empty);

        void RequestEnd() => ui.BeginInvoke(() =>
        {
            if (ReferenceEquals(session, current))
                End();
        });
    }

    private void Tick(object? sender, EventArgs args)
    {
        var remaining = (session?.Ends ?? 0) - Environment.TickCount64;
        if (remaining <= 0)
        {
            End();
            return;
        }
        if (status is not null)
            status.Text = $"Cleaning Mode · {(remaining + 999) / 1000}s\nEsc to stop";
    }

    private void End()
    {
        timer.Stop();
        session = null;
        block?.Dispose();
        block = null;
        status = null;
        var current = overlay;
        overlay = null;
        current?.Close();
    }
}
