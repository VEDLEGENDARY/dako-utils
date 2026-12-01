using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Dako;

internal sealed class SettingsChanges(AppSettings before, AppSettings after)
{
    private static readonly PropertyInfo[] Properties = typeof(AppSettings).GetProperties().Where(p => p.CanRead).ToArray();
    private readonly HashSet<string> changed = Properties.Where(p =>
        p.Name == nameof(AppSettings.InstalledFeatures)
            ? !before.InstalledFeatures.SetEquals(after.InstalledFeatures)
            : !Equals(p.GetValue(before), p.GetValue(after))).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    internal bool Any => changed.Count > 0;
    internal bool Has(params string[] names) => names.Any(changed.Contains);
    internal bool StartsWith(string prefix) => changed.Any(property => property.StartsWith(prefix, StringComparison.Ordinal));
    internal bool Features => Has(nameof(AppSettings.InstalledFeatures));

    internal bool Affects(string id) => id switch
    {
        AppSwitcherFeature.Id => Has(nameof(AppSettings.SwitcherTakeover)),
        BluetoothSleepFeature.Id => Has(nameof(AppSettings.BluetoothOffDuringSleep)),
        ClipboardFeature.Id => StartsWith("Clipboard") || Has(nameof(AppSettings.CleanClipboardHistoryLinks)),
        ConnectedDevicesFeature.Id => Has(nameof(AppSettings.AccessoryNotices)),
        AutoQuitFeature.Id => Has(nameof(AppSettings.AutoQuitApps)),
        DynamicIslandFeature.Id => Features || StartsWith("Island") || StartsWith("KeepAwake") ||
            Has(nameof(AppSettings.MenuBar), nameof(AppSettings.WindowsKeySystemMenu)),
        InputFeature.Id => Has(nameof(AppSettings.Input)),
        KeepAwakeFeature.Id => StartsWith("KeepAwake"),
        QuitProtectionFeature.Id => StartsWith("QuitProtection") || Has(nameof(AppSettings.ProtectedApps)),
        ShelfFeature.Id => Has(nameof(AppSettings.ShelfShowDropZone)),
        SnippetsFeature.Id => Has(nameof(AppSettings.TextSnippets), nameof(AppSettings.SnippetApps)),
        SoundFeature.Id => Has(nameof(AppSettings.LowerVolumeOnHeadphoneDisconnect), nameof(AppSettings.HeadphoneDisconnectVolume),
            nameof(AppSettings.AudioFavorites), nameof(AppSettings.AudioDevicePriority)),
        SystemMonitorFeature.Id => StartsWith("Monitor") || Has(nameof(AppSettings.NetworkSpeedUnit)),
        WindowLayoutFeature.Id => Has(nameof(AppSettings.WindowEdgeSnap)),
        _ => false
    };
}
