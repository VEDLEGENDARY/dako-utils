using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed class MediaToolsFeature : IOpenableFeature
{
    internal const string Id = "media-tools";
    private Window? overlay;
    private CancellationTokenSource? active;

    public void Dispose()
    {
        active?.Cancel();
        overlay?.Close();
    }
    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityMediaToolsOpenMediaTools"), Open);

    public void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeatureMediaTools"), 460, 410, Build, window => overlay = window);

    private FrameworkElement Build(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(15) };
        var path = UtilityUi.Text(Dako.ShellStrings.Text("UtilityMediaToolsChooseOneOrMoreLocal"));
        panel.Children.Add(path);
        var mode = new ComboBox { ItemsSource = new[] { "Compress to MP4", "Make GIF", "Convert to PNG", "Convert to JPEG",
            "Extract Audio (M4A)", "Convert to WebP", "Extract Audio (WAV)", "Convert to WebM" }, SelectedIndex = 0 };
        string[] extensions = ["mp4", "gif", "png", "jpg", "m4a", "webp", "wav", "webm"];
        panel.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityMediaToolsOutputFormat")));
        System.Windows.Automation.AutomationProperties.SetName(mode, "Output format");
        panel.Children.Add(mode);
        var quality = new ComboBox { ItemsSource = new[] { "Higher quality", "Balanced", "Smaller file" }, SelectedIndex = 1 };
        System.Windows.Automation.AutomationProperties.SetName(quality, "MP4 quality");
        var qualityRow = new StackPanel();
        qualityRow.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityMediaToolsMPQuality")));
        qualityRow.Children.Add(quality);
        panel.Children.Add(qualityRow);
        string[] inputs = [];
        var choose = UtilityUi.Button(Dako.ShellStrings.Text("UtilityMediaToolsChooseMedia"), () =>
        {
            var open = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Media|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.jpg;*.png;*.webp;*.gif;*.wav;*.mp3;*.m4a|All files|*.*",
                Multiselect = true
            };
            if (open.ShowDialog(owner) == true)
            {
                inputs = open.FileNames;
                path.Text = inputs.Length == 1 ? Path.GetFileName(inputs[0]) : $"{inputs.Length} files selected";
            }
        });
        panel.Children.Add(choose);
        var clearFiles = UtilityUi.Button(Dako.ShellStrings.Text("UtilityMediaToolsClearMediaSelection"), () =>
        {
            inputs = [];
            path.Text = "Choose one or more local media files.";
        });
        panel.Children.Add(clearFiles);
        string? watermark = null;
        var watermarkName = UtilityUi.Text(Dako.ShellStrings.Text("UtilityMediaToolsNoWatermark"));
        var chooseWatermark = UtilityUi.Button(Dako.ShellStrings.Text("UtilityMediaToolsChoosePNGWatermark"), () =>
        {
            var open = new Microsoft.Win32.OpenFileDialog { Filter = "PNG image|*.png" };
            if (open.ShowDialog(owner) != true)
                return;
            watermark = open.FileName;
            watermarkName.Text = Path.GetFileName(watermark);
        });
        chooseWatermark.ToolTip = "Place the PNG at its original size in the bottom-right corner.";
        var clearWatermark = UtilityUi.Button(Dako.ShellStrings.Text("UtilityMediaToolsClearWatermark"), () =>
        {
            watermark = null;
            watermarkName.Text = "No watermark";
        });
        var watermarkControls = new StackPanel();
        watermarkControls.Children.Add(watermarkName);
        watermarkControls.Children.Add(chooseWatermark);
        watermarkControls.Children.Add(clearWatermark);
        panel.Children.Add(watermarkControls);
        mode.SelectionChanged += (_, _) =>
        {
            watermarkControls.Visibility = mode.SelectedIndex is 4 or 6 ? Visibility.Collapsed : Visibility.Visible;
            qualityRow.Visibility = mode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        var status = UtilityUi.Text(string.Empty);
        var run = new Button { Content = "Export…" };
        var progress = new Controls.TaskProgress();
        panel.Children.Add(run);
        panel.Children.Add(progress);
        panel.Children.Add(status);
        owner.Closed += (_, _) => active?.Cancel();
        run.Click += async (_, _) =>
        {
            if (active is not null || inputs.Length == 0)
                return;

            string ext = extensions[Math.Max(0, mode.SelectedIndex)];
            var selectedWatermark = ext is "m4a" or "wav" ? null : watermark;
            var crf = quality.SelectedIndex switch { 0 => 19, 2 => 32, _ => 26 };
            string? singleOutput = null;
            string? batchFolder = null;
            if (inputs.Length == 1)
            {
                var save = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = Path.GetFileNameWithoutExtension(inputs[0]) + "-export",
                    DefaultExt = ext, Filter = $"{ext.ToUpperInvariant()}|*.{ext}"
                };
                if (save.ShowDialog(owner) != true)
                    return;
                singleOutput = save.FileName;
                if (IsSourcePath(singleOutput, inputs[0], selectedWatermark))
                {
                    status.Text = "Choose a different output file.";
                    return;
                }
            }
            else
            {
                var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Choose an export folder" };
                if (folder.ShowDialog(owner) != true)
                    return;
                batchFolder = folder.FolderName;
            }
            using var cancel = new CancellationTokenSource();
            active = cancel;
            choose.IsEnabled = clearFiles.IsEnabled = mode.IsEnabled = watermarkControls.IsEnabled = quality.IsEnabled = false;
            run.IsEnabled = false;
            status.Text = string.Empty;
            progress.Begin(string.Format(ShellStrings.Text("TaskProgressExport"), 1, inputs.Length), cancel.Cancel, hasFraction: true);
            int exported = 0;
            int failed = 0;
            string? lastError = null;
            try
            {
                for (int index = 0; index < inputs.Length; index++)
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    var input = inputs[index];
                    progress.SetPhase(string.Format(ShellStrings.Text("TaskProgressExport"), index + 1, inputs.Length));
                    try
                    {
                        await Export(input, singleOutput, batchFolder, ext, selectedWatermark, cancel.Token, crf);
                        exported++;
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        SettingsStore.Log(error);
                        failed++;
                        lastError = $"{Path.GetFileName(input)}: {error.Message}";
                    }
                    progress.Report((index + 1d) / inputs.Length);
                }
                status.Text = failed == 0 ? $"Exported {exported} of {inputs.Length}." :
                    $"Exported {exported} of {inputs.Length}. {failed} failed.\n{lastError}";
                if (failed == 0) progress.Complete(ShellStrings.Text("TaskProgressComplete"));
                else progress.Reset();
            }
            catch (OperationCanceledException)
            {
                progress.Reset();
                status.Text = $"Export canceled. Exported {exported} of {inputs.Length}.";
            }
            finally
            {
                active = null;
                choose.IsEnabled = clearFiles.IsEnabled = mode.IsEnabled = watermarkControls.IsEnabled = quality.IsEnabled = true;
                run.IsEnabled = true;
            }
        };
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    internal static async Task Export(string input, string? output, string? batchFolder, string ext, string? watermark,
        CancellationToken cancellation, int mp4Crf = 26)
    {
        cancellation.ThrowIfCancellationRequested();
        if (output is not null && IsSourcePath(output, input, watermark))
            throw new IOException("Choose a different output file.");
        if ((output is null) == (batchFolder is null))
            throw new ArgumentException("Choose either an output file or a batch folder.");
        var folder = batchFolder ?? Path.GetDirectoryName(output!)!;
        var temp = Path.Combine(folder, $".{Guid.NewGuid():N}.{ext}");
        try
        {
            await Ffmpeg.Run(ExportArguments(input, temp, ext, watermark, mp4Crf), cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!File.Exists(temp) || new FileInfo(temp).Length == 0)
                throw new InvalidDataException("FFmpeg returned an empty export.");
            if (output is not null)
            {
                File.Move(temp, output, overwrite: true);
                return;
            }
            var stem = Path.GetFileNameWithoutExtension(input) + "-export";
            for (int suffix = 1; ; suffix++)
            {
                cancellation.ThrowIfCancellationRequested();
                var destination = Path.Combine(folder, suffix == 1 ? $"{stem}.{ext}" : $"{stem}-{suffix}.{ext}");
                try { File.Move(temp, destination); }
                catch (Exception error) when ((error is IOException or UnauthorizedAccessException) &&
                    (File.Exists(destination) || Directory.Exists(destination))) { continue; }
                break;
            }
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SettingsStore.Log(error); }
        }
    }

    private static bool IsSourcePath(string output, string input, string? watermark)
    {
        var destination = Path.GetFullPath(output);
        return string.Equals(destination, Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase) ||
            watermark is not null && string.Equals(destination, Path.GetFullPath(watermark), StringComparison.OrdinalIgnoreCase);
    }

    private static string[] ExportArguments(string input, string output, string ext, string? watermark, int mp4Crf)
    {
        var filter = ext switch
        {
            "gif" => "fps=12,scale='min(960,iw)':-1:flags=lanczos",
            "mp4" => "pad=ceil(iw/2)*2:ceil(ih/2)*2",
            _ => null
        };
        string[] video = watermark is not null
            ? ["-i", watermark, "-filter_complex",
                $"[0:v][1:v]overlay=x=max(0\\,W-w-12):y=max(0\\,H-h-12){(filter is null ? "" : "," + filter)}[out]",
                "-map", "[out]", .. ext is "mp4" or "webm" ? new[] { "-map", "0:a:0?" } : Array.Empty<string>()]
            : filter is null ? [] : ["-vf", filter];
        string[] codec = ext switch
        {
            "png" or "jpg" => ["-frames:v", "1", "-update", "1"],
            "webp" => ["-frames:v", "1", "-c:v", "libwebp"],
            "m4a" => ["-vn", "-c:a", "aac", "-b:a", "160k"],
            "wav" => ["-vn", "-c:a", "pcm_s16le"],
            "webm" => ["-c:v", "libvpx-vp9", "-crf", "31", "-b:v", "0", "-c:a", "libopus"],
            "mp4" => ["-c:v", "libx264", "-preset", "medium", "-crf", mp4Crf.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-c:a", "aac", "-movflags", "+faststart"],
            _ => []
        };
        return ["-hide_banner", "-loglevel", "error", "-nostdin", "-abort_on", "empty_output_stream",
            "-i", input, .. video, .. codec, output];
    }
}
