using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dako;

internal static class WindowAppInfo
{
    private static readonly Dictionary<string, ImageSource?> icons = new(StringComparer.OrdinalIgnoreCase);

    internal static string? Executable(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.MainModule?.FileName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    internal static ImageSource? Icon(string? executable)
    {
        if (executable is null)
            return null;
        if (icons.TryGetValue(executable, out var cached))
            return cached;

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

        if (icons.Count >= 128)
            icons.Clear();
        icons[executable] = image;
        return image;
    }
}
