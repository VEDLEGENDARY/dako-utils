using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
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
    private readonly Func<IslandCaptureState?> read;
    private readonly Func<Task> toggle;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool pending;
    internal IslandRecordingShortcut(Func<IslandCaptureState?> read, Func<Task> toggle)
    {
        this.read = read;
        this.toggle = toggle;
        IslandControlTile.Configure(this, "recording", Text("IslandScreenRecording"), Run);
        IslandControlTile.SetTitle(this, Text("IslandScreenRecording"));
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
        var state = read();
        IsEnabled = state is { Busy: false } && !pending;
        Refresh(state?.Recording == true, state?.Recording == true ? "stopRecording" : "recording",
            Color.FromRgb(255, 69, 58), whiteInk: true);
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
