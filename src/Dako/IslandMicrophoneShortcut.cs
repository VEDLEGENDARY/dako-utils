using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using static Dako.ShellStrings;

namespace Dako;

// Audio ownership stays with SoundFeature; hiding this view never restores or
// disposes a microphone request made by the mixer or its global shortcut.
internal sealed class IslandMicrophoneShortcut : IslandControlToggleTile
{
    private readonly Func<bool?> read;
    private readonly Action toggle;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool failed;
    private string? displayedTitle;

    internal IslandMicrophoneShortcut(Func<bool?> read, Action toggle)
    {
        this.read = read;
        this.toggle = toggle;
        IslandControlTile.Configure(this, "microphone", Text("IslandMuteMicrophone"), Toggle);
        IsEnabled = false;
        Loaded += (_, _) => { if (IsVisible) { RefreshState(); timer.Start(); } };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            if (IsVisible) { RefreshState(); timer.Start(); } else timer.Stop();
        };
        Unloaded += (_, _) => timer.Stop();
        timer.Tick += (_, _) => RefreshState();
    }

    internal void RefreshState()
    {
        if (!IsLoaded || !IsVisible) return;
        try
        {
            var muted = read();
            failed = false;
            IsEnabled = muted is not null;
            Refresh(muted == true, muted == true ? "microphoneMuted" : "microphone", Color.FromRgb(255, 69, 58), whiteInk: true);
            var title = Text(muted == true ? "IslandUnmuteMicrophone" : "IslandMuteMicrophone");
            if (displayedTitle != title)
            {
                IslandControlTile.SetTitle(this, title);
                displayedTitle = title;
            }
            else ToolTip = title;
            AutomationProperties.SetHelpText(this, muted is null ? Text("IslandNoMicrophones") : title);
            if (muted is null) ToolTip = Text("IslandNoMicrophones");
        }
        catch (Exception error) when (IsAudioError(error))
        {
            if (!failed) SettingsStore.Log(error);
            failed = true;
            IsEnabled = false;
            ToolTip = Text("IslandMicrophoneFailed");
            AutomationProperties.SetHelpText(this, Text("IslandMicrophoneFailed"));
        }
    }

    private void Toggle()
    {
        if (!IsEnabled) return;
        try { toggle(); }
        catch (Exception error) when (IsAudioError(error))
        {
            SettingsStore.Log(error);
            RefreshState();
            ToolTip = Text("IslandMicrophoneFailed");
            AutomationProperties.SetHelpText(this, Text("IslandMicrophoneFailed"));
            return;
        }
        RefreshState();
    }

    private static bool IsAudioError(Exception error) => error is COMException or UnauthorizedAccessException or InvalidOperationException;
}
