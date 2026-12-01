using System;
using System.IO;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dako;

internal static class WindowAppInfo
{
    private static readonly LruCache<string, ImageSource?> Icons = new(128, StringComparer.OrdinalIgnoreCase);

    internal static string? Executable(uint processId) => ProcessCatalog.Executable(processId);

    internal static ImageSource? Icon(string? executable) =>
        executable is null ? null : Icons.GetOrAdd(executable, ReadIcon);

    private static ImageSource? ReadIcon(string executable)
    {
        ImageSource? image = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(executable);
            if (icon is not null)
            {
                image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(40, 40));
                image.Freeze();
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            SettingsStore.Log(error);
        }

        return image;
    }
}
