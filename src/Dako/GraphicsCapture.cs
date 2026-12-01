using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class GraphicsCapture
{
    private static string? unsupportedExecutable;

    internal static async Task<BitmapSource> GrabDisplayAsync(Forms.Screen display, CancellationToken cancellation)
    {
        var bounds = display.Bounds;
        var monitor = MonitorFromPoint(new NativePoint { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 }, 0);
        string? selector = monitor == IntPtr.Zero ? null : FormattableString.Invariant($"hmonitor={unchecked((ulong)monitor.ToInt64())}");
        return await GrabAsync(selector, bounds, showPointer: false, cancellation);
    }

    internal static Task<BitmapSource> GrabWindowAsync(IntPtr window, Drawing.Rectangle frame, Drawing.Rectangle visible,
        bool showPointer, CancellationToken cancellation)
    {
        uint process = WindowService.ProcessId(window);
        return GrabAsync(WindowSelector(window, frame, visible, showPointer), visible, showPointer, cancellation, () =>
            process != 0 && WindowService.Foreground == window && WindowService.ProcessId(window) == process &&
            WindowService.Bounds(window) == frame);
    }

    internal static string? WindowSelector(IntPtr window, Drawing.Rectangle frame, Drawing.Rectangle visible, bool showPointer)
    {
        if (showPointer || window == IntPtr.Zero || frame.Width <= 0 || frame.Height <= 0 || frame != visible)
            return null;
        return FormattableString.Invariant($"hwnd={unchecked((ulong)window.ToInt64())}");
    }

    private static async Task<BitmapSource> GrabAsync(string? selector, Drawing.Rectangle bounds, bool showPointer,
        CancellationToken cancellation, Func<bool>? canCopyScreen = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var executable = selector is not null ? Ffmpeg.ExecutablePath : null;
        if (selector is not null && executable is not null &&
            !string.Equals(executable, unsupportedExecutable, StringComparison.OrdinalIgnoreCase))
        {
            string file = Path.Combine(Path.GetTempPath(), $"dako-capture-{Guid.NewGuid():N}.png");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var filter = $"gfxcapture={selector}:capture_cursor=0,hwdownload,format=bgra";
                await Ffmpeg.Run(["-nostdin", "-hide_banner", "-loglevel", "error", "-filter_complex", filter,
                    "-frames:v", "1", "-update", "1", file], timeout.Token);
                var bitmap = ClipboardVault.Bitmap(await File.ReadAllBytesAsync(file, timeout.Token));
                if (bitmap.PixelWidth == bounds.Width && bitmap.PixelHeight == bounds.Height)
                    return bitmap;
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                if (error.Message.Contains("No such filter", StringComparison.OrdinalIgnoreCase) ||
                    error.Message.Contains("Filter not found", StringComparison.OrdinalIgnoreCase))
                    unsupportedExecutable = executable;
            }
            finally
            {
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SettingsStore.Log(error); }
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return await Task.Run(() =>
        {
            if (canCopyScreen?.Invoke() == false)
                throw new InvalidOperationException(ShellStrings.Text("CaptureOpenWindow"));
            return ScreenCapture.Grab(bounds, showPointer);
        }, cancellation);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { internal int X, Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);
}
