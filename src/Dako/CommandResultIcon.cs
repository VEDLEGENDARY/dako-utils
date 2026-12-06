using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dako.Icons;
using Dako.Motion;

namespace Dako;

internal sealed class CommandResultIcon : Grid
{
    private int revision;

    public CommandResultIcon()
    {
        Width = Height = 28;
        IsHitTestVisible = false;
        DataContextChanged += (_, _) => Refresh();
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => revision++;
    }

    private async void Refresh()
    {
        int requested = ++revision;
        Children.Clear();
        if (DataContext is not QuickAction item) return;

        QuickCategory category = item.Category;
        string path = item.Search;
        var fallback = new Border { CornerRadius = new CornerRadius(6), Child = IconRegistry.Create(category switch
        {
            QuickCategory.Apps => Icon.Apps,
            QuickCategory.Windows => Icon.Window,
            QuickCategory.Files => item.Label.StartsWith("Folder · ", StringComparison.Ordinal) ? Icon.Folder : Icon.File,
            QuickCategory.Clipboard or QuickCategory.Snippets => Icon.Clipboard,
            QuickCategory.Shortcuts => Icon.Keyboard,
            QuickCategory.Menus => Icon.Menu,
            _ => Icon.Tools
        }) };
        fallback.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        Children.Add(fallback);
        if (!IsLoaded || path.Length == 0 || category is not (QuickCategory.Apps or QuickCategory.Files))
            return;
        if (category == QuickCategory.Apps && path.Contains('!') && !Path.IsPathRooted(path))
            path = @"shell:AppsFolder\" + path;
        var image = await CommandShellIcons.Get(path);
        if (requested == revision && image is not null)
        {
            Children.Clear();
            var tile = new Border { CornerRadius = new CornerRadius(6), Child = new Image { Source = image, Stretch = Stretch.Uniform } };
            tile.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
            Children.Add(tile);
            if (IsVisible && Theme.Environment.Motion == MotionLevel.Full) MotionEffects.Enter(tile);
        }
    }
}

internal static class CommandShellIcons
{
    private const int Capacity = 300;
    private static readonly object Gate = new();
    private static readonly SemaphoreSlim Workers = new(2);
    private static readonly LinkedList<(string Path, Task<BitmapSource?> Image)> Recent = new();
    private static readonly Dictionary<string, LinkedListNode<(string Path, Task<BitmapSource?> Image)>> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    internal static Task<BitmapSource?> Get(string path)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var existing))
            {
                Recent.Remove(existing);
                Recent.AddFirst(existing);
                return existing.Value.Image;
            }

            var image = ReadAsync(path);
            Cache.Add(path, Recent.AddFirst((path, image)));
            if (Recent.Count > Capacity)
            {
                Cache.Remove(Recent.Last!.Value.Path);
                Recent.RemoveLast();
            }
            return image;
        }
    }

    private static async Task<BitmapSource?> ReadAsync(string path)
    {
        await Workers.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Read(path)).ConfigureAwait(false); }
        finally { Workers.Release(); }
    }

    private static BitmapSource? Read(string path)
    {
        var apartment = CoInitializeEx(IntPtr.Zero, 0);
        IShellItemImageFactory? factory = null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            var id = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, in id, out factory) < 0 ||
                factory is null || factory.GetImage(new Size(56, 56), 4, out bitmap) < 0 || bitmap == IntPtr.Zero)
                return null;
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (factory is not null) Marshal.ReleaseComObject(factory);
            if (apartment >= 0) CoUninitialize();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Size(int width, int height)
    {
        private readonly int width = width;
        private readonly int height = height;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, in Guid id,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
