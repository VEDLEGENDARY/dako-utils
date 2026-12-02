using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Dako.Icons;
using Dako.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal partial class IslandTimerPage : UserControl
{
    private readonly IslandTimer clock;
    private readonly Func<AppSettings> read;
    private readonly Action<AppSettings> save;
    private readonly Action changed;
    private readonly Button[] modes;
    private readonly List<Action> refreshOptions = [];
    private TimerMode selected;
    private bool updatingRuler;
    internal RollingText Clock { get; } = new(weight: FontWeights.Thin);
    private readonly IconMorph runGlyph = new() { Width = 28, Height = 28, Symbol = Icon.Play };

    internal IslandTimerPage(IslandTimer clock, Func<AppSettings> read, Action<AppSettings> save, Action changed)
    {
        this.clock = clock;
        this.read = read;
        this.save = save;
        this.changed = changed;
        selected = clock.Mode;
        InitializeComponent();
        Reading.Child = Clock;
        runGlyph.SetResourceReference(IconMorph.InkProperty, "Island.TimerInk");
        RunPause.Content = runGlyph;

        modes = [TimerModeTab, PomodoroModeTab, StopwatchModeTab];
        Ruler.ValueChanged += (_, _) =>
        {
            if (updatingRuler || !CanEditPreset) return;
            int minutes = (int)Ruler.Value;
            if (minutes != Preset)
            {
                var settings = read();
                save(selected == TimerMode.Pomodoro
                    ? settings with { IslandPomodoroFocusMinutes = minutes }
                    : settings with { IslandTimerMinutes = minutes });
                UpdateTimer();
            }
        };
        AddOption("IslandPomodoroShortBreak", 60, settings => settings.IslandPomodoroShortBreakMinutes,
            (settings, value) => settings with { IslandPomodoroShortBreakMinutes = value }, minutes: true);
        AddOption("IslandPomodoroLongBreak", 60, settings => settings.IslandPomodoroLongBreakMinutes,
            (settings, value) => settings with { IslandPomodoroLongBreakMinutes = value }, minutes: true);
        AddOption("IslandPomodoroInterval", 24, settings => settings.IslandPomodoroLongBreakInterval,
            (settings, value) => settings with { IslandPomodoroLongBreakInterval = value });
        AddOption("IslandPomodoroSessions", 24, settings => settings.IslandPomodoroTotalSessions,
            (settings, value) => settings with { IslandPomodoroTotalSessions = value });
        Render();
    }

    private bool SameMode => clock.Active && selected == clock.Mode;
    private bool ShowsOptions => selected == TimerMode.Pomodoro && !SameMode;
    private bool CanEditPreset => selected != TimerMode.Stopwatch && !SameMode;
    private int Preset => selected == TimerMode.Pomodoro ? read().IslandPomodoroFocusMinutes : read().IslandTimerMinutes;
    internal double FallbackHeight => ShowsOptions ? 166 : 130;

    private void ChooseMode(object sender, RoutedEventArgs args)
    {
        if (sender is not Button button) return;
        selected = (TimerMode)Array.IndexOf(modes, button);
        UpdateTimer();
    }

    private void StartOrReset(object sender, RoutedEventArgs args)
    {
        if (SameMode)
            clock.Reset();
        else
        {
            var settings = read();
            clock.Start(selected, settings.IslandTimerMinutes, new PomodoroConfiguration(settings.IslandPomodoroFocusMinutes,
                settings.IslandPomodoroShortBreakMinutes, settings.IslandPomodoroLongBreakMinutes,
                settings.IslandPomodoroLongBreakInterval, settings.IslandPomodoroTotalSessions));
        }
        UpdateTimer();
    }

    private void ToggleRunning(object sender, RoutedEventArgs args)
    {
        clock.Toggle();
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        Render();
        changed();
    }

    internal void Render()
    {
        bool sameMode = SameMode;
        Modes.Visibility = sameMode ? Visibility.Collapsed : Visibility.Visible;
        Phase.Visibility = sameMode ? Visibility.Visible : Visibility.Collapsed;
        Phase.Text = Text(clock.Completed ? "IslandPomodoroDone" : clock.Finished ? "IslandTimerFinished" :
            selected == TimerMode.Pomodoro ? clock.IsBreak ? "IslandPomodoroBreak" : "IslandPomodoroFocus" :
            selected == TimerMode.Stopwatch ? "IslandStopwatch" : "IslandTimer");
        if (sameMode && selected == TimerMode.Pomodoro)
            Phase.Text += $"  {clock.SessionNumber}/{clock.TotalSessions}";

        if (TryFindResource(sameMode ? "Font.TimerReading" : "Font.Display") is double size)
            Clock.SetSize(size, size * 1.16);
        if (TryFindResource("Island.TimerInk") is Brush ink) Clock.Ink = ink;
        Reading.Width = sameMode ? double.NaN : 84;
        int preset = Preset;
        Clock.Update(sameMode ? clock.Display : selected == TimerMode.Stopwatch ? "00:00" :
            preset >= 60 ? $"{preset / 60}:{preset % 60:00}:00" : $"{preset:00}:00", selected != TimerMode.Stopwatch);
        StartReset.Content = sameMode ? "×" : Text("IslandTimerStart");
        LabelAction(StartReset, Text(sameMode ? "IslandTimerReset" : "IslandTimerStart"));

        RunPause.Visibility = sameMode && !clock.Completed ? Visibility.Visible : Visibility.Collapsed;
        runGlyph.Symbol = clock.Running ? Icon.Pause : Icon.Play;
        LabelAction(RunPause, Text((clock.Finished, selected, clock.IsBreak, clock.Running) switch
        {
            (true, TimerMode.Pomodoro, true, _) => "IslandTimerStartFocus",
            (true, TimerMode.Pomodoro, false, _) => "IslandTimerStartBreak",
            (true, _, _, _) => "IslandTimerRestart",
            (_, _, _, true) => "IslandPause",
            _ => "IslandTimerResume"
        }));

        for (int index = 0; index < modes.Length; index++)
        {
            bool current = index == (int)selected;
            modes[index].Tag = current ? "True" : null;
            AutomationProperties.SetItemStatus(modes[index], current ? Text("IslandTimerModeSelected") : string.Empty);
        }
        Options.Visibility = ShowsOptions ? Visibility.Visible : Visibility.Collapsed;
        if (ShowsOptions)
            foreach (var refresh in refreshOptions) refresh();
        Ruler.Visibility = sameMode ? Visibility.Collapsed :
            selected == TimerMode.Stopwatch ? Visibility.Hidden : Visibility.Visible;
        Ruler.IsEnabled = CanEditPreset;
        updatingRuler = true;
        try { Ruler.Value = preset; }
        finally { updatingRuler = false; }
    }

    private void AddOption(string key, int max, Func<AppSettings, int> valueOf,
        Func<AppSettings, int, AppSettings> update, bool minutes = false)
    {
        var title = Text(key);
        var label = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(StyleProperty, "Type.Caption");
        label.SetResourceReference(TextBlock.ForegroundProperty, "Island.LabelSecondary");
        var value = new TextBlock();
        value.SetResourceReference(StyleProperty, "Type.BodyStrong");
        value.SetResourceReference(TextBlock.ForegroundProperty, "Island.TimerInk");
        var content = new StackPanel();
        content.Children.Add(label);
        content.Children.Add(value);
        var button = new Button { Content = content, ToolTip = title, Padding = new Thickness(4, 0, 4, 0) };
        button.SetResourceReference(StyleProperty, "TimerModeButton");
        button.SetResourceReference(MinHeightProperty, "Control.Compact");

        string Format(int amount) => minutes ? string.Format(Text("IslandTimerMinutes"), amount)
            : amount.ToString(CultureInfo.CurrentCulture);
        refreshOptions.Add(() =>
        {
            value.Text = Format(valueOf(read())) + " ⌄";
            AutomationProperties.SetName(button, title + " " + Format(valueOf(read())));
        });
        button.Click += (_, _) =>
        {
            var menu = new SurfaceContextMenu { PlacementTarget = button };
            int current = valueOf(read());
            for (int candidate = 1; candidate <= max; candidate++)
            {
                int selectedValue = candidate;
                var item = new MenuItem { Header = Format(candidate), IsCheckable = true, IsChecked = candidate == current };
                item.Click += (_, _) =>
                {
                    save(update(read(), selectedValue));
                    UpdateTimer();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        Options.Children.Add(button);
    }

    private static void LabelAction(Button button, string label)
    {
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }
}
