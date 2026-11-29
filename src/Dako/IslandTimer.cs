using System;
using System.Diagnostics;

namespace Dako;

internal sealed class IslandTimer
{
    private readonly Stopwatch stopwatch = new();
    private TimeSpan duration;
    internal TimerMode Mode { get; private set; }
    internal bool Active { get; private set; }
    internal bool Running => stopwatch.IsRunning;
    internal bool Finished { get; private set; }
    internal bool IsBreak { get; private set; }
    internal bool IsLongBreak => IsBreak && sessions % configuration.LongBreakInterval == 0;
    private int sessions;
    private PomodoroConfiguration configuration = new();
    internal bool Completed => Mode == TimerMode.Pomodoro && Finished && !IsBreak && sessions + 1 >= configuration.TotalSessions;
    internal int SessionNumber => Math.Min(configuration.TotalSessions, sessions + (IsBreak ? 0 : 1));
    internal int TotalSessions => configuration.TotalSessions;

    internal TimeSpan Value => Mode == TimerMode.Stopwatch
        ? stopwatch.Elapsed
        : TimeSpan.FromTicks(Math.Max(0, duration.Ticks - stopwatch.Elapsed.Ticks));

    internal void Start(TimerMode mode, int minutes, PomodoroConfiguration? pomodoro = null)
    {
        Reset();
        Mode = mode;
        configuration = pomodoro ?? new();
        duration = TimeSpan.FromMinutes(mode == TimerMode.Pomodoro ? configuration.FocusMinutes : minutes);
        Active = true;
        stopwatch.Start();
    }

    internal void Tick()
    {
        if (Mode == TimerMode.Stopwatch || !stopwatch.IsRunning || Value > TimeSpan.Zero)
            return;
        stopwatch.Stop();
        Finished = true;
    }

    internal void Toggle()
    {
        if (Finished && Mode == TimerMode.Pomodoro)
        {
            if (Completed)
            {
                Reset();
                return;
            }
            IsBreak = !IsBreak;
            if (IsBreak)
                sessions++;
            duration = TimeSpan.FromMinutes(IsBreak
                ? sessions % configuration.LongBreakInterval == 0 ? configuration.LongBreakMinutes : configuration.ShortBreakMinutes
                : configuration.FocusMinutes);
            Finished = false;
            stopwatch.Restart();
        }
        else if (Finished)
            Start(Mode, (int)duration.TotalMinutes);
        else if (Running)
            stopwatch.Stop();
        else if (Active)
            stopwatch.Start();
    }

    internal void Reset()
    {
        stopwatch.Reset();
        Active = Finished = IsBreak = false;
        sessions = 0;
    }

    internal string Display
    {
        get
        {
            var seconds = Mode == TimerMode.Stopwatch ? (long)Value.TotalSeconds : (long)Math.Ceiling(Value.TotalSeconds);
            return seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
                : $"{seconds / 60:00}:{seconds % 60:00}";
        }
    }

    internal string CompactDisplay => FormatCompact(Value, Mode);

    internal static string FormatCompact(TimeSpan value, TimerMode mode)
    {
        long wholeSeconds = (long)Math.Max(0, value.TotalSeconds);
        if (wholeSeconds >= 3600)
            return $"{wholeSeconds / 3600}h{wholeSeconds / 60 % 60:00}";
        if (mode == TimerMode.Stopwatch)
            return $"{wholeSeconds / 60:00}:{wholeSeconds % 60:00}";
        long remaining = (long)Math.Ceiling(Math.Max(0, value.TotalSeconds));
        return remaining >= 60
            ? string.Format(ShellStrings.Text("IslandCompactTimerMinutes"), remaining / 60)
            : string.Format(ShellStrings.Text("IslandCompactTimerSeconds"), remaining);
    }
}

internal enum TimerMode { Timer, Pomodoro, Stopwatch }

internal sealed record PomodoroConfiguration(int FocusMinutes = 25, int ShortBreakMinutes = 5,
    int LongBreakMinutes = 15, int LongBreakInterval = 4, int TotalSessions = 4);
