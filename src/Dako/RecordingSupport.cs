using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal static class RecordingSupport
{
    internal static FrameworkElement Create(Window owner, Func<AppSettings> read, Action<AppSettings> save)
    {
        var root = new StackPanel { Margin = new Thickness(14) };
        root.Children.Add(UtilityUi.Text(Text("RecordingSupportTitle"), 17));
        root.Children.Add(UtilityUi.Text(Text("RecordingSupportHint")));
        var status = UtilityUi.Text(string.Empty);
        root.Children.Add(status);
        bool closed = false;
        bool checking = false;
        var locate = new Button { Content = Text("RecordingSupportLocate"), Margin = new Thickness(2), Padding = new Thickness(6, 4, 6, 4) };
        var automatic = new Button { Content = Text("RecordingSupportAutomatic"), Margin = new Thickness(2), Padding = new Thickness(6, 4, 6, 4) };
        automatic.Click += (_, _) =>
        {
            try { save(read() with { FfmpegPath = null }); Refresh(); }
            catch (Exception error) { status.Text = error.Message; }
        };
        owner.Closed += (_, _) => closed = true;
        owner.Activated += (_, _) => { if (!closed && !checking) Refresh(); };
        locate.Click += async (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "FFmpeg (ffmpeg.exe)|ffmpeg.exe", CheckFileExists = true };
            if (dialog.ShowDialog(owner) != true) return;
            checking = true;
            locate.IsEnabled = automatic.IsEnabled = false;
            status.Text = Text("RecordingSupportChecking");
            try
            {
                var version = await Ffmpeg.ValidateAsync(dialog.FileName);
                if (closed) return;
                save(read() with { FfmpegPath = dialog.FileName });
                Refresh();
                status.ToolTip = version;
            }
            catch (Exception error) { if (!closed) status.Text = error.Message; }
            finally { checking = false; if (!closed) RefreshButtons(); }
        };
        root.Children.Add(locate);
        root.Children.Add(automatic);
        root.Children.Add(UtilityUi.Button(Text("RecordingSupportDownload"), () => Process.Start(new ProcessStartInfo(
            "https://ffmpeg.org/download.html#build-windows") { UseShellExecute = true })));
        root.Loaded += (_, _) => Refresh();
        Refresh();
        return root;

        void Refresh()
        {
            bool environment = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DAKO_FFMPEG"));
            status.Text = Text(environment ? "RecordingSupportEnvironment" : Ffmpeg.Available ? "RecordingSupportReady" : "RecordingSupportUnavailable");
            status.ToolTip = Ffmpeg.ExecutablePath ?? read().FfmpegPath;
            RefreshButtons();
        }
        void RefreshButtons()
        {
            bool environment = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DAKO_FFMPEG"));
            locate.IsEnabled = !checking && !environment;
            automatic.IsEnabled = !checking && !environment && read().FfmpegPath is not null;
        }
    }
}
