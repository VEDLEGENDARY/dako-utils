using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Dako.MenuPanel;

internal static class TrayWallpaper
{
    private sealed record Display(string Id, string Title, System.Drawing.Rectangle Bounds, string? CurrentPath);
    private sealed record ImageFile(string Path, BitmapSource Preview);

    internal static FrameworkElement Create()
    {
        var root = new StackPanel();
        var displays = new ComboBox { DisplayMemberPath = nameof(Display.Title), Margin = new Thickness(0, 0, 0, 6) };
        AutomationProperties.SetName(displays, "Wallpaper display");
        root.Children.Add(displays);
        var displayStatus = Status();
        root.Children.Add(displayStatus);
        var images = new StackPanel { Orientation = Orientation.Horizontal };
        var strip = new ScrollViewer
        {
            Content = images,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(strip);
        var status = Status();
        root.Children.Add(status);
        var tiles = new List<(Button Tile, ImageFile File)>();
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string? folder = string.IsNullOrEmpty(pictures) ? null : Path.Combine(pictures, "Wallpapers");
        string? appliedPath = null;
        CancellationTokenSource? search = null;
        bool scanned = false;
        var actions = new WrapPanel();
        actions.Children.Add(TrayPanelSections.Button("Choose folder…", ChooseFolder));
        actions.Children.Add(TrayPanelSections.Button("Background settings", () => UtilityUi.ShellOpen("ms-settings:personalization-background")));
        root.Children.Add(actions);

        displays.SelectionChanged += (_, _) =>
        {
            appliedPath = (displays.SelectedItem as Display)?.CurrentPath;
            strip.IsEnabled = displays.SelectedItem is Display;
            UpdateSelection();
        };
        root.IsVisibleChanged += (_, _) =>
        {
            if (root.IsVisible) Load();
            else CancelScan();
        };
        root.Loaded += (_, _) => Load();
        root.Unloaded += (_, _) => CancelScan();
        return root;

        void Load()
        {
            if (!root.IsLoaded || !root.IsVisible) return;
            var preferred = (displays.SelectedItem as Display)?.Id;
            try
            {
                using var service = new WallpaperService();
                var available = service.Displays();
                var owner = Window.GetWindow(root);
                var handle = owner is null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
                var active = handle == IntPtr.Zero ? Forms.Screen.FromPoint(Forms.Cursor.Position) : Forms.Screen.FromHandle(handle);
                displays.ItemsSource = available;
                displays.SelectedItem = available.FirstOrDefault(item => item.Id == preferred)
                    ?? available.FirstOrDefault(item => item.Bounds == active.Bounds) ?? available.FirstOrDefault();
                displayStatus.Text = displays.SelectedItem is null ? "No display is available for a wallpaper change." : "";
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                displays.ItemsSource = null;
                displayStatus.Text = "Windows wallpaper controls are unavailable. Open Background settings to try there.";
            }
            displays.IsEnabled = strip.IsEnabled = displays.SelectedItem is Display;
            if (!scanned) _ = Scan();
        }

        void ChooseFolder()
        {
            var picker = new OpenFolderDialog { Title = "Choose a local wallpaper folder" };
            var owner = Window.GetWindow(root);
            if ((owner is null ? picker.ShowDialog() : picker.ShowDialog(owner)) != true) return;
            if (!IsLocalFolder(picker.FolderName))
            {
                status.Text = "Choose a folder on a local drive.";
                return;
            }
            CancelScan();
            folder = picker.FolderName;
            scanned = false;
            images.Children.Clear();
            tiles.Clear();
            if (root.IsVisible) _ = Scan();
        }

        async Task Scan()
        {
            if (search is not null) return;
            var request = new CancellationTokenSource();
            search = request;
            string? userFolder = folder;
            status.Text = "Reading wallpaper thumbnails…";
            try
            {
                var results = await Task.Run(() => FindImages(userFolder, request.Token), request.Token);
                if (request.IsCancellationRequested || !root.IsVisible) return;
                foreach (var result in results)
                {
                    var tile = new Button
                    {
                        Width = 72, Height = 44, Margin = new Thickness(3, 2, 3, 4), Padding = new Thickness(0),
                        Style = OverlayHost.ShellStyle("ShellButton"),
                        Content = new Image { Source = result.Preview, Width = 68, Height = 40, Stretch = Stretch.UniformToFill,
                            Clip = new RectangleGeometry(new Rect(0, 0, 68, 40), 7, 7) },
                        ToolTip = Path.GetFileNameWithoutExtension(result.Path),
                        RenderTransformOrigin = new Point(.5, .5)
                    };
                    AutomationProperties.SetName(tile, "Apply " + tile.ToolTip + " as wallpaper");
                    var scale = new ScaleTransform(1, 1);
                    tile.RenderTransform = scale;
                    tile.MouseEnter += (_, _) => Scale(1.04);
                    tile.MouseLeave += (_, _) => Scale(1);
                    tile.Click += (_, _) => Apply(result, tile);
                    tiles.Add((tile, result));
                    images.Children.Add(tile);

                    void Scale(double value)
                    {
                        if ((Theme.Environment.Motion != Dako.Motion.MotionLevel.Full)) return;
                        var motion = new DoubleAnimation(scale.ScaleX, value, TimeSpan.FromMilliseconds(100)) { FillBehavior = FillBehavior.Stop };
                        scale.ScaleX = scale.ScaleY = value;
                        scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
                        scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
                    }
                }
                scanned = true;
                UpdateSelection();
                status.Text = results.Count == 0 ? "No supported wallpaper images were found." : "";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = "These wallpaper thumbnails could not be loaded.";
            }
            finally
            {
                if (ReferenceEquals(search, request)) search = null;
                request.Dispose();
            }
        }

        void CancelScan()
        {
            search?.Cancel();
            search = null;
        }

        void Apply(ImageFile image, Button tile)
        {
            if (displays.SelectedItem is not Display target) return;
            try
            {
                using var service = new WallpaperService();
                service.Apply(target.Id, image.Path);
                appliedPath = image.Path;
                UpdateSelection();
                status.Text = "Wallpaper applied to " + target.Title + ".";
                if ((Theme.Environment.Motion == Dako.Motion.MotionLevel.Full) && tile.Content is Image preview)
                    preview.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(200))
                    { FillBehavior = FillBehavior.Stop });
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = "Windows could not change this display’s wallpaper. Open Background settings to try there.";
            }
        }

        void UpdateSelection()
        {
            foreach (var (tile, file) in tiles)
            {
                bool active = string.Equals(file.Path, appliedPath, StringComparison.OrdinalIgnoreCase);
                tile.SetResourceReference(Control.BorderBrushProperty, active ? "Selection.Stroke" : "Separator");
                tile.SetResourceReference(Control.BorderThicknessProperty, "Focus.Thickness");
                AutomationProperties.SetItemStatus(tile, active ? "Current wallpaper" : "");
            }
        }
    }

    private static TextBlock Status()
    {
        var text = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        return text;
    }

    private static bool IsLocalFolder(string folder) =>
        Path.GetPathRoot(folder) is { Length: 3 } root && !root.StartsWith(@"\\", StringComparison.Ordinal) &&
        new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

    private static List<ImageFile> FindImages(string? userFolder, CancellationToken cancellation)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var stock = string.IsNullOrEmpty(windows) ? null : Path.Combine(windows, "Web", "Wallpaper");
        var results = new List<ImageFile>();
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2,
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string? folder in new[] { userFolder, stock })
        {
            if (folder is null || !IsLocalFolder(folder) || !Directory.Exists(folder)) continue;
            int count = 0;
            foreach (string path in Directory.EnumerateFiles(folder, "*", options).Take(96))
            {
                cancellation.ThrowIfCancellationRequested();
                if (Path.GetExtension(path).ToUpperInvariant() is not (".JPG" or ".JPEG" or ".PNG" or ".BMP") ||
                    !unique.Add(path)) continue;
                try
                {
                    using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (file.Length > 32 * 1024 * 1024) continue;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = file;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 144;
                    bitmap.DecodePixelHeight = 88;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    results.Add(new(path, bitmap));
                    if (++count == 12) break;
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or
                    NotSupportedException or UnauthorizedAccessException or COMException) { }
            }
        }
        return results;
    }

    private sealed class WallpaperService : IDisposable
    {
        private readonly IDesktopWallpaper native = (IDesktopWallpaper)new DesktopWallpaper();

        internal Display[] Displays()
        {
            var screens = Forms.Screen.AllScreens;
            var result = new List<Display>();
            Marshal.ThrowExceptionForHR(native.GetMonitorDevicePathCount(out uint count));
            for (uint index = 0; index < count; index++)
            {
                if (native.GetMonitorDevicePathAt(index, out string id) < 0 || string.IsNullOrEmpty(id) ||
                    native.GetMonitorRECT(id, out var rect) != 0) continue;
                var bounds = System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                int screenIndex = Array.FindIndex(screens, screen => screen.Bounds == bounds);
                string label = $"Display {(screenIndex >= 0 ? (uint)screenIndex + 1 : index + 1)}";
                var path = native.GetWallpaper(id, out string wallpaper) == 0 ? wallpaper : null;
                result.Add(new(id, label, bounds, path));
            }
            return result.ToArray();
        }

        internal void Apply(string monitorId, string path)
        {
            if (native.GetMonitorRECT(monitorId, out _) != 0)
                throw new InvalidOperationException("The selected display is no longer attached.");
            int result = native.SetWallpaper(monitorId, path);
            Marshal.ThrowExceptionForHR(result);
            if (result != 0)
                throw new InvalidOperationException("Windows did not accept the wallpaper change.");
        }

        public void Dispose() => Marshal.ReleaseComObject(native);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
    }

    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaper;

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
        [PreserveSig] int GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitorId);
        [PreserveSig] int GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out NativeRect bounds);
    }
}
