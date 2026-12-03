using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal readonly record struct IslandCaptureState(bool Recording, bool Busy);

internal sealed class IslandScreenshotShortcut : Button
{
    private bool pending;
    internal IslandScreenshotShortcut(Func<Task> capture)
    {
        IslandControlTile.Configure(this, "screenshot", Text("IslandScreenshot"), Run);
        IslandControlTile.SetTitle(this, Text("IslandScreenshot"));
        Loaded += (_, _) => IsEnabled = !pending;
        async void Run()
        {
            if (pending) return;
            pending = true;
            IsEnabled = false;
            try { await capture(); }
            catch (Exception error) { SettingsStore.Log(error); ToolTip = Text("IslandCaptureFailed"); }
            finally { pending = false; if (IsLoaded) IsEnabled = true; }
        }
    }
}

internal sealed class IslandRecordingShortcut : IslandControlToggleTile
{
    private readonly Func<CaptureFeature?> capture;
    private readonly Func<Task> toggle;
    private CaptureFeature? watched;
    private bool pending;
    internal IslandRecordingShortcut(Func<CaptureFeature?> capture, Func<Task> toggle)
    {
        this.capture = capture;
        this.toggle = toggle;
        IslandControlTile.Configure(this, "recording", Text("IslandScreenRecording"), Run);
        IslandControlTile.SetTitle(this, Text("IslandScreenRecording"));
        IsEnabled = false;
        Loaded += (_, _) => SyncWatch();
        IsVisibleChanged += (_, _) => SyncWatch();
        Unloaded += (_, _) => SetWatch(null);
    }

    private void SyncWatch()
    {
        SetWatch(IsLoaded && IsVisible ? capture() : null);
        RefreshState();
    }

    private void SetWatch(CaptureFeature? feature)
    {
        if (ReferenceEquals(watched, feature)) return;
        if (watched is not null) watched.StateChanged -= RefreshState;
        watched = feature;
        if (watched is not null) watched.StateChanged += RefreshState;
    }

    private void RefreshState()
    {
        if (!IsLoaded || !IsVisible) return;
        var state = watched?.State;
        IsEnabled = state is { Busy: false } && !pending;
        Refresh(state?.Recording == true, state?.Recording == true ? "stopRecording" : "recording",
            Dako.ThemeInk.Color("Recording.Signal"), whiteInk: true);
        AutomationProperties.SetHelpText(this, state is null ? Text("IslandControlUnavailable")
            : Text(state.Value.Recording ? "IslandStopRecording" : "IslandScreenRecording"));
    }

    private async void Run()
    {
        if (pending || !IsEnabled) return;
        pending = true;
        RefreshState();
        try { await toggle(); }
        catch (Exception error) { SettingsStore.Log(error); ToolTip = Text("IslandCaptureFailed"); }
        finally { pending = false; RefreshState(); }
    }
}
