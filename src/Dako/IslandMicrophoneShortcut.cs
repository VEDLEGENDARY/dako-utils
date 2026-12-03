using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

// Audio ownership stays with SoundFeature; hiding this view never restores or
// disposes a microphone request made by the mixer or its global shortcut.
internal sealed class IslandMicrophoneShortcut : IslandControlToggleTile
{
    private readonly Func<bool> available;
    private readonly Action toggle;
    private IDisposable? watch;
    private string? displayedTitle;

    internal IslandMicrophoneShortcut(Func<bool> available, Action toggle)
    {
        this.available = available;
        this.toggle = toggle;
        IslandControlTile.Configure(this, "microphone", Text("IslandMuteMicrophone"), Toggle);
        IsEnabled = false;
        Loaded += (_, _) => SyncWatch();
        IsVisibleChanged += (_, _) => SyncWatch();
        Unloaded += (_, _) => StopWatching();
    }

    private void SyncWatch()
    {
        if (!IsLoaded || !IsVisible)
        {
            StopWatching();
            return;
        }
        if (available()) watch ??= AudioModel.Watch(RefreshState);
        else StopWatching();
        RefreshState(AudioModel.Current);
    }

    private void StopWatching()
    {
        watch?.Dispose();
        watch = null;
    }

    private void RefreshState(AudioSnapshot? snapshot)
    {
        if (!IsLoaded || !IsVisible) return;
        var muted = available() ? snapshot?.MicrophonesMuted : null;
        IsEnabled = muted is not null;
        Refresh(muted == true, muted == true ? "microphoneMuted" : "microphone", Dako.ThemeInk.Color("Recording.Signal"), whiteInk: true);
        var title = Text(muted == true ? "IslandUnmuteMicrophone" : "IslandMuteMicrophone");
        if (displayedTitle != title)
        {
            IslandControlTile.SetTitle(this, title);
            displayedTitle = title;
        }
        var detail = muted is null ? Text("IslandNoMicrophones") : title;
        ToolTip = detail;
        AutomationProperties.SetHelpText(this, detail);
    }

    private void Toggle()
    {
        if (!IsEnabled) return;
        try { toggle(); }
        catch (Exception error) when (IsAudioError(error))
        {
            SettingsStore.Log(error);
            RefreshState(AudioModel.Current);
            ToolTip = Text("IslandMicrophoneFailed");
            AutomationProperties.SetHelpText(this, Text("IslandMicrophoneFailed"));
            return;
        }
    }

    private static bool IsAudioError(Exception error) => error is COMException or UnauthorizedAccessException or InvalidOperationException;
}
