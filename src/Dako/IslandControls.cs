using System;
using System.Linq;
using System.Windows;
using static Dako.ShellStrings;

namespace Dako;

internal static class IslandControls
{
    internal const string DefaultHidden = "keyboardLight,microphone,screenshot,recording,speedTest,panel,commandBar,scratchpad";
    internal static readonly string[] All = ["volume", "brightness", "keyboardLight", "music", "mixer", "keepAwake", "timer", "calendar",
        "microphone", "screenshot", "recording", "speedTest", "panel", "commandBar", "scratchpad"];
    internal static readonly string[] Supported = ["volume", "brightness", "music", "mixer", "keepAwake", "timer", "calendar", "microphone", "screenshot", "recording", "speedTest", "panel", "commandBar", "scratchpad"];
    internal static bool IsPrimary(string id) => id is "music" or "volume" or "brightness" or "keyboardLight";
    internal static string[] Ordered(AppSettings settings) => settings.IslandControlOrder.Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Concat(All).Where(id => All.Contains(id, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToArray();
    internal static bool Shown(AppSettings settings, string id) => !settings.IslandHiddenControls.Split(',').Contains(id, StringComparer.Ordinal);
    internal static string[] Visible(AppSettings settings, Func<string, bool> available) => Ordered(settings)
        .Where(id => Shown(settings, id) && available(id)).ToArray();
    internal static AppSettings Show(AppSettings settings, string id, bool shown)
    {
        var hidden = settings.IslandHiddenControls.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (shown) hidden.Remove(id); else hidden.Add(id);
        return settings with { IslandHiddenControls = string.Join(',', hidden.Order(StringComparer.Ordinal)) };
    }
    internal static AppSettings Move(AppSettings settings, string id, int direction)
    {
        var order = Ordered(settings).ToList();
        var shortcuts = order.Where(item => Supported.Contains(item) && !IsPrimary(item)).ToArray();
        var index = Array.IndexOf(shortcuts, id);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= shortcuts.Length) return settings;
        int first = order.IndexOf(id), second = order.IndexOf(shortcuts[target]);
        (order[first], order[second]) = (order[second], order[first]);
        return settings with { IslandControlOrder = string.Join(',', order) };
    }
    internal static AppSettings Place(AppSettings settings, string source, string target)
    {
        if (source == target || IsPrimary(source) || IsPrimary(target) ||
            !Supported.Contains(source) || !Supported.Contains(target)) return settings;
        var order = Ordered(settings).ToList();
        int from = order.IndexOf(source), to = order.IndexOf(target);
        order.RemoveAt(from);
        order.Insert(to, source);
        return settings with { IslandControlOrder = string.Join(',', order) };
    }
    internal static string Title(string id) => Text(id switch
    {
        "volume" => "IslandControlVolume", "brightness" => "IslandBrightness", "music" => "IslandControlMusic", "mixer" => "IslandMixer",
        "keepAwake" => "IslandKeepAwake", "timer" => "IslandTimer", "calendar" => "IslandCalendar",
        "microphone" => "IslandMuteMicrophone",
        "screenshot" => "IslandScreenshot", "recording" => "IslandScreenRecording", "speedTest" => "SpeedTestRun",
        "panel" => "IslandAppPanel", "commandBar" => "IslandCommandBar", "scratchpad" => "IslandScratchpad", _ => id
    });

    internal static FrameworkElement Settings(Func<AppSettings> read, Action<AppSettings> save, Func<string, bool> available, Action<string>? setup = null)
        => new IslandControlsEditor(read, save, available, setup);
}
