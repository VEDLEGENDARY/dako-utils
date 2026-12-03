using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Dako;

internal sealed class ExplorerImageFeature(HotkeyService hotkeys, Func<IntPtr> lastApp) : IFeature
{
    internal const string Id = "explorer-image-paste";
    private IDisposable? shortcut;

    public void Start() => shortcut = hotkeys.Register("explorer.paste-image", "Paste Image as PNG in File Explorer",
        3, 0x49, () => SaveInExplorer(WindowService.Foreground));

    public void Dispose()
    {
        shortcut?.Dispose();
        shortcut = null;
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var button = UtilityUi.Button(Dako.ShellStrings.Text("UtilityExplorerImageSaveClipboardImageInFile"), () => SaveInExplorer(lastApp()));
            button.ToolTip = hotkeys.Describe("explorer.paste-image");
            return button;
        }
    }

    private static void SaveInExplorer(IntPtr hwnd)
    {
        try
        {
            var directory = ExplorerImage.Folder(hwnd);
            if (directory is null)
                throw new InvalidOperationException("Open a single folder in File Explorer and try again.");
            var image = Clipboard.GetImage() ?? throw new InvalidOperationException("Copy an image first.");
            ExplorerImage.Save(image, directory, DateTime.Now);
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(error.Message, ShellStrings.Text("UtilityExplorerImageSaveClipboardImageInFile"));
        }
    }
}

internal static class ExplorerImage
{
    internal static string? Folder(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || Type.GetTypeFromProgID("Shell.Application") is not { } type)
            return null;
        object? shell = null;
        object? windows = null;
        try
        {
            shell = Activator.CreateInstance(type);
            windows = ((dynamic)shell!).Windows();
            string? folder = null;
            int matches = 0;
            var count = (int)((dynamic)windows!).Count;
            for (var i = 0; i < count; i++)
            {
                object? entry = null;
                try
                {
                    entry = ((dynamic)windows!).Item(i);
                    if (entry is null)
                        continue;
                    dynamic browser = entry;
                    if (new IntPtr(Convert.ToInt64(browser.HWND)) != hwnd)
                        continue;
                    if (!string.Equals(Path.GetFileName((string)browser.FullName), "explorer.exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (++matches > 1)
                        return null;
                    string location = browser.LocationURL;
                    if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile
                        && !uri.IsUnc && Directory.Exists(uri.LocalPath))
                        folder = uri.LocalPath;
                }
                catch (COMException) { }
                finally { Release(entry); }
            }
            return folder;
        }
        catch (COMException) { return null; }
        finally
        {
            Release(windows);
            Release(shell);
        }
    }

    internal static string Save(BitmapSource image, string directory, DateTime now)
    {
        var name = $"Clipboard {now:yyyy-MM-dd HH-mm-ss}";
        var temp = Path.Combine(directory, ".dako-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                ScreenCapture.WritePng(image, file);
            for (var attempt = 0; attempt < 1000; attempt++)
            {
                var label = attempt == 0 ? name : $"{name} ({attempt + 1})";
                var path = Path.Combine(directory, label + ".png");
                try
                {
                    File.Move(temp, path);
                    return path;
                }
                catch (IOException) when (File.Exists(path)) { }
            }
            throw new IOException("A free PNG filename could not be found.");
        }
        finally { File.Delete(temp); }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }
}
