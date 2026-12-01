using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class RecordingBackend
{
    private static string? compatibleEncoder;
    private static string? testedExecutable;

    internal static async Task<string[]?> TryHardwareAsync(Drawing.Rectangle area, CancellationToken cancellation)
    {
        // Desktop Duplication output indices are adapter-local. With one display, output 0 is unambiguous.
        var displays = Forms.Screen.AllScreens;
        if (displays.Length != 1 || !displays[0].Bounds.Contains(area) || (area.Width & 1) != 0 || (area.Height & 1) != 0 ||
            Ffmpeg.ExecutablePath is not { } executable)
            return null;
        if (!string.Equals(executable, testedExecutable, StringComparison.OrdinalIgnoreCase))
        {
            var options = Input(new Drawing.Rectangle(displays[0].Bounds.Location, new Drawing.Size(128, 128)), displays[0].Bounds);
            string? found = null;
            foreach (var encoder in new[] { "h264_nvenc", "h264_amf" })
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    await Ffmpeg.Run([.. options, "-frames:v", "1", "-c:v", encoder, "-f", "null", "-"], timeout.Token);
                    found = encoder;
                    break;
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
                catch (Exception error) when (error is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
            }
            testedExecutable = executable;
            compatibleEncoder = found;
        }
        return compatibleEncoder is { } selected
            ? [.. Input(area, displays[0].Bounds), "-c:v", selected] : null;
    }

    private static string[] Input(Drawing.Rectangle area, Drawing.Rectangle display) =>
        ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i",
            FormattableString.Invariant($"ddagrab=output_idx=0:framerate=30:offset_x={area.X - display.X}:offset_y={area.Y - display.Y}:video_size={area.Width}x{area.Height}")];
}
