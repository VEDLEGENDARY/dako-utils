using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Dako.MenuBar;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class DesktopSettingsModel(AppSettings initial, Action<AppSettings> save, Action<bool> setIsland)
    : INotifyPropertyChanged
{
    private AppSettings settings = initial;
    private bool canOpenIsland;
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanOpenIsland => canOpenIsland;
    public bool IslandEnabled { get => settings.InstalledFeatures.Contains(DynamicIslandFeature.Id);
        set { if (value != IslandEnabled) { setIsland(value); Notify(); } } }
    public bool WindowsKeySystemMenu { get => settings.WindowsKeySystemMenu;
        set => Change(WindowsKeySystemMenu, value, current => current with { WindowsKeySystemMenu = value }); }
    public bool IslandCompact { get => settings.IslandCompact;
        set => Change(IslandCompact, value, current => current with { IslandCompact = value }); }
    public bool IslandTopBar { get => settings.IslandTopBar;
        set => Change(IslandTopBar, value, current => current with { IslandTopBar = value }); }
    public bool IslandShowCodexActivity { get => settings.IslandShowCodexActivity;
        set => Change(IslandShowCodexActivity, value, current => current with { IslandShowCodexActivity = value }); }
    public bool Compact { get => settings.Compact;
        set => Change(Compact, value, current => current with { Compact = value }); }
    public bool RunAtStartup { get => settings.RunAtStartup;
        set => Change(RunAtStartup, value, current => current with { RunAtStartup = value }); }
    public bool IslandAttachedNotch { get => settings.IslandAttachedNotch;
        set => Change(IslandAttachedNotch, value, current => current with { IslandAttachedNotch = value }); }
    public bool RoundedGlass { get => settings.RoundedGlass;
        set => Change(RoundedGlass, value, current => current with { RoundedGlass = value }); }

    private MenuBarPreferences MenuBar => settings.MenuBar ?? new();
    public bool SolidMenuBar { get => MenuBar.Solid;
        set => Change(SolidMenuBar, value, current => current with { MenuBar = MenuBar with { Solid = value } }); }
    public bool CompactMenuBar { get => MenuBar.Compact;
        set => Change(CompactMenuBar, value, current => current with { MenuBar = MenuBar with { Compact = value } }); }
    public bool ClockSeconds { get => MenuBar.ClockSeconds;
        set => Change(ClockSeconds, value, current => current with { MenuBar = MenuBar with { ClockSeconds = value } }); }
    public bool ClockDay { get => MenuBar.ClockDay;
        set => Change(ClockDay, value, current => current with { MenuBar = MenuBar with { ClockDay = value } }); }

    internal Motion.MotionLevel MotionLevel => settings.MotionLevel;
    public string MotionLabel => Text("MotionSetting") + " · " + Text(MotionKey(MotionLevel));
    internal static string MotionKey(Motion.MotionLevel level) => level switch
    {
        Motion.MotionLevel.Calm => "MotionCalm",
        Motion.MotionLevel.Off => "MotionOff",
        _ => "MotionFull"
    };
    internal void SetMotion(Motion.MotionLevel level) =>
        Change(MotionLevel, level, current => current with { MotionLevel = level }, nameof(MotionLabel));

    internal MenuBarClock Clock => MenuBar.Clock;
    internal bool UseBlueAccent => settings.UseBlueAccent;
    public string ClockLabel => Text("ClockFormat") + " · " + Text(ClockKey(Clock));
    public string AccentLabel => Text("AccentSource") + " · " + Text(UseBlueAccent ? "AccentBlue" : "AccentWindows");

    internal static string ClockKey(MenuBarClock clock) => clock switch
    {
        MenuBarClock.TwelveHour => "ClockTwelveHour",
        MenuBarClock.TwentyFourHour => "ClockTwentyFourHour",
        _ => "ClockSystemFormat"
    };

    internal void SetClock(MenuBarClock clock) =>
        Change(Clock, clock, current => current with { MenuBar = MenuBar with { Clock = clock } }, nameof(ClockLabel));

    internal void SetAccent(bool blue) =>
        Change(UseBlueAccent, blue, current => current with { UseBlueAccent = blue }, nameof(AccentLabel));

    internal void Apply(AppSettings current, bool islandAvailable)
    {
        var before = settings;
        var beforeBar = MenuBar;
        settings = current;
        var afterBar = MenuBar;
        if (canOpenIsland != islandAvailable)
        {
            canOpenIsland = islandAvailable;
            Notify(nameof(CanOpenIsland));
        }

        Changed(before.InstalledFeatures.Contains(DynamicIslandFeature.Id), IslandEnabled, nameof(IslandEnabled));
        Changed(before.WindowsKeySystemMenu, WindowsKeySystemMenu, nameof(WindowsKeySystemMenu));
        Changed(before.IslandCompact, IslandCompact, nameof(IslandCompact));
        Changed(before.IslandTopBar, IslandTopBar, nameof(IslandTopBar));
        Changed(before.IslandShowCodexActivity, IslandShowCodexActivity, nameof(IslandShowCodexActivity));
        Changed(before.Compact, Compact, nameof(Compact));
        Changed(before.RunAtStartup, RunAtStartup, nameof(RunAtStartup));
        Changed(before.IslandAttachedNotch, IslandAttachedNotch, nameof(IslandAttachedNotch));
        Changed(before.RoundedGlass, RoundedGlass, nameof(RoundedGlass));
        Changed(before.MotionLevel, MotionLevel, nameof(MotionLabel));
        Changed(before.UseBlueAccent, UseBlueAccent, nameof(AccentLabel));
        Changed(beforeBar.Solid, afterBar.Solid, nameof(SolidMenuBar));
        Changed(beforeBar.Compact, afterBar.Compact, nameof(CompactMenuBar));
        Changed(beforeBar.ClockSeconds, afterBar.ClockSeconds, nameof(ClockSeconds));
        Changed(beforeBar.ClockDay, afterBar.ClockDay, nameof(ClockDay));
        Changed(beforeBar.Clock, afterBar.Clock, nameof(ClockLabel));
    }

    private void Changed<T>(T oldValue, T newValue, string property)
    {
        if (!Equals(oldValue, newValue)) Notify(property);
    }

    private void Change<T>(T oldValue, T newValue, Func<AppSettings, AppSettings> update,
        [CallerMemberName] string property = "")
    {
        if (Equals(oldValue, newValue))
            return;
        var before = settings;
        save(update(before));
        // A managed or failed write keeps the previous value. Restore the clicked control.
        if (ReferenceEquals(before, settings))
            Notify(property);
    }

    private void Notify([CallerMemberName] string property = "") =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
