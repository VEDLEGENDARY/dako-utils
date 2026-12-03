using System;
using Dako.Controls;
using Dako.Icons;
using Dako.Motion;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako;

internal sealed record ShelfItem(Guid Id, string? Text, string[]? Files, bool OwnsScreenshot = false)
{
    public string Label => OwnsScreenshot && Text is not null ? Text : Files is { Length: 1 } ? Path.GetFileName(Files[0]) :
        Files is { Length: > 1 } ? $"{Files.Length} files" : Text is { Length: > 70 } ? Text[..70] + "…" : Text ?? "";
}

internal sealed class ShelfFeature(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save) : IFeature
{
    internal const string Id = "file-shelf";
    private const string ShelfDragFormat = "Dako.Shelf.Drag";
    private Window? overlay;
    private Action? refresh;
    private WindowEvents? dragEvents;
    private Window? dropZone;
    private IDisposable? dropZoneExpiry;
    private static readonly string Screenshots = Path.Combine(SettingsStore.LocalDirectoryPath, "Shelf");

    public void Start(FeatureContext context)
    {
        context.Own(hotkeys.Register("shelf.open", Text("ShelfOpen"), 3, 0x4A, Open));
        SettingsChanged();
    }

    public void SettingsChanged()
    {
        if (read().ShelfShowDropZone)
        {
            if (dragEvents is null)
            {
                try { dragEvents = new(0x000E, 0x000F, OnDragEvent, windowObjectsOnly: false); }
                catch (InvalidOperationException error) { SettingsStore.Log(error); }
            }
        }
        else
            StopDropDetection();
    }

    public void Dispose()
    {
        StopDropDetection();
        overlay?.Close();
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var panel = new StackPanel();
            panel.Children.Add(UtilityUi.Button(Text("ShelfOpen"), Open));
            panel.Children.Add(SettingsSchema.ToggleControl(Text("ShelfShowDropZone"),
                read().ShelfShowDropZone, enabled => save(read() with { ShelfShowDropZone = enabled })));
            return panel;
        }
    }

    private void OnDragEvent(uint type, IntPtr source)
    {
        if (type == 0x000F)
        {
            CloseDropZone();
            return;
        }
        if (dropZone is not null || overlay?.IsVisible == true || dragEvents is null ||
            WindowService.IsFullscreen(WindowService.Foreground))
            return;

        var window = OverlayHost.Create(Text("ShelfDropZone"), false, 210, 68, layered: true);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        var surface = new Border
        {
            AllowDrop = true,
            Child = new TextBlock { Text = Text("ShelfDropZone"), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center }
        };
        surface.SetResourceReference(Border.CornerRadiusProperty, "Radius.Panel");
        surface.SetResourceReference(Border.BorderThicknessProperty, "Glass.BorderThickness");
        surface.SetResourceReference(Border.BorderBrushProperty, "ShellBorder");
        surface.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        surface.DragOver += OnDragOver;
        surface.Drop += (_, args) =>
        {
            OnDrop(surface, args);
            window.Dispatcher.BeginInvoke(() => { if (dropZone == window) CloseDropZone(); });
        };
        window.Content = surface;
        var point = Forms.Cursor.Position;
        var work = Forms.Screen.FromPoint(point).WorkingArea;
        window.SourceInitialized += (_, _) => PlaceDropZone(window, work, point);
        window.Loaded += (_, _) => PlaceDropZone(window, work, point);
        dropZone = window;
        window.Show();
        if (dropZone == window)
            dropZoneExpiry = UiScheduler.Current.After(window.Dispatcher, TimeSpan.FromSeconds(30), CloseDropZone);
    }

    private static void PlaceDropZone(Window window, System.Drawing.Rectangle work, System.Drawing.Point point)
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var height = (int)Math.Ceiling(window.Height * dpi.DpiScaleY);
        const int offset = 24;
        var top = point.Y + offset + height <= work.Bottom ? point.Y + offset : point.Y - offset - height;
        var gap = Math.Clamp(top - work.Top, 0, Math.Max(0, work.Height - height));
        OverlayHost.Position(window, work, true, point.X, gap);
    }

    private void CloseDropZone()
    {
        dropZoneExpiry?.Dispose();
        dropZoneExpiry = null;
        var window = dropZone;
        dropZone = null;
        window?.Close();
    }

    private void StopDropDetection()
    {
        dragEvents?.Dispose();
        dragEvents = null;
        CloseDropZone();
    }
    internal void Open() => UtilityUi.Show(overlay, Text("FeatureShelf"), 410, 330, Build, window =>
    {
        overlay = window;
        if (window is null)
            refresh = null;
    });

    internal void AddScreenshot(BitmapSource image)
    {
        var id = Guid.NewGuid();
        var path = ScreenshotPath(id);
        Directory.CreateDirectory(Screenshots);
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew))
                ScreenCapture.WritePng(image, file);
            Add(new ShelfItem(id, $"Screenshot {DateTime.Now:g}", [path], OwnsScreenshot: true));
            if (!read().ShelfItems.Any(item => item.Id == id))
                throw new InvalidOperationException("The screenshot could not be added to the Shelf.");
        }
        finally
        {
            if (!read().ShelfItems.Any(item => item.Id == id))
                File.Delete(path);
        }
    }

    internal void AddClip(ClipboardItem clip)
    {
        if (clip is { Kind: ClipKind.Image, Image: { } image })
        {
            AddScreenshot(ClipboardVault.Bitmap(image));
            return;
        }
        if (CreateItem(clip.Text, clip.Files) is not { } item)
            throw new InvalidOperationException("This clip is too large for Shelf.");
        Add(item);
        if (!read().ShelfItems.Any(entry => entry.Id == item.Id))
            throw new InvalidOperationException("The clip could not be added to Shelf.");
    }

    internal bool AddFiles(string[] paths)
    {
        if (paths.Any(path => !File.Exists(path) && !Directory.Exists(path)) || CreateItem(null, paths.ToArray()) is not { } item)
            return false;
        Add(item);
        return read().ShelfItems.Any(entry => entry.Id == item.Id);
    }

    private static RichRow PresentShelfItem(ShelfItem item)
    {
        if (item.OwnsScreenshot && item.Files is { Length: > 0 } files)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 40;
                image.UriSource = new Uri(files[0], UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return new(item.Label, Icon.Capture, Thumbnail: image);
            }
            catch (Exception error) when (error is IOException or NotSupportedException or UriFormatException)
            {
                return new(item.Label, Icon.Capture);
            }
        }
        if (item.Files?.Length > 0) return new(item.Label, Icon.File);
        if (Uri.TryCreate(item.Text, UriKind.Absolute, out var link) && link.Scheme is "https" or "http")
            return new(link.Host + " · " + item.Label, Icon.Network);
        if (item.Text is { Length: 7 } color && color[0] == '#' &&
            uint.TryParse(color.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
        {
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return new(item.Label, Icon.Brightness, brush);
        }
        return new(item.Label, Icon.Note);
    }

    private static void AnimateDropTarget(FrameworkElement target)
    {
        var scale = new ScaleTransform(1, 1);
        var motion = new SpringDriver(1, Tokens.Glide, value => scale.ScaleX = scale.ScaleY = value, .001);
        target.RenderTransformOrigin = new Point(.5, .5);
        target.RenderTransform = scale;
        target.DragEnter += (_, _) => motion.To(1.015);
        target.DragLeave += (_, _) => motion.To(1);
        target.Drop += (_, _) => { motion.SnapTo(1.025); motion.To(1, Tokens.Settle); };
        target.Unloaded += (_, _) => motion.SnapTo(1);
    }

    private FrameworkElement Build(Window window)
    {
        var root = new DockPanel { Margin = new Thickness(14), AllowDrop = true, Background = System.Windows.Media.Brushes.Transparent };
        var header = UtilityUi.Text(Dako.ShellStrings.Text("UtilityShelfDropFilesTextOrLinks"), 17);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var search = new TextBox { ToolTip = "Search Shelf", Margin = new Thickness(0, 0, 0, 6), Style = OverlayHost.ShellStyle("ShellSearch") };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search Shelf");
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);
        var filter = new ComboBox { ItemsSource = new[] { "All items", "Files and folders", "Links", "Text", "Screenshots" }, SelectedIndex = 0 };
        System.Windows.Automation.AutomationProperties.SetName(filter, "Shelf item type");
        DockPanel.SetDock(filter, Dock.Top);
        root.Children.Add(filter);
        var count = UtilityUi.Text(string.Empty);
        DockPanel.SetDock(count, Dock.Top);
        root.Children.Add(count);
        var controls = new WrapPanel();
        DockPanel.SetDock(controls, Dock.Bottom);
        root.Children.Add(controls);
        var additions = new WrapPanel { Margin = new Thickness(0, 5, 0, 2) };
        DockPanel.SetDock(additions, Dock.Top);
        root.Children.Add(additions);
        var summary = UtilityUi.Text(string.Empty);
        summary.MaxHeight = 40;
        DockPanel.SetDock(summary, Dock.Bottom);
        root.Children.Add(summary);
        var list = new RichList<ShelfItem, Guid>(item => item.Id, PresentShelfItem);
        root.Children.Add(list);
        void Refresh()
        {
            var items = read().ShelfItems;
            var matches = items.Where(item => Matches(item, search.Text.Trim()) && MatchesType(item, filter.SelectedIndex)).ToArray();
            list.Reconcile(matches);
            count.Text = string.Format(Text("UtilityShelfShowingItems"), matches.Length, items.Count);
        }
        search.TextChanged += (_, _) => Refresh();
        filter.SelectionChanged += (_, _) => Refresh();
        list.SelectionChanged += (_, _) =>
        {
            var item = list.SelectedItem as ShelfItem;
            summary.Text = item?.Files is { } files ? string.Join(" · ", files) : item?.Text ?? "";
            summary.ToolTip = summary.Text.Length > 0 ? summary.Text : null;
        };
        refresh = Refresh;
        Refresh();
        var selectedOrigin = new Point();
        ShelfItem? dragged = null;
        list.PreviewMouseLeftButtonDown += (_, args) =>
        {
            selectedOrigin = args.GetPosition(list);
            var container = ItemsControl.ContainerFromElement(list, args.OriginalSource as DependencyObject) as ListBoxItem;
            dragged = container?.Content as ShelfItem;
        };
        list.PreviewMouseMove += (_, args) =>
        {
            if (dragged is not { } item || args.LeftButton != MouseButtonState.Pressed)
                return;
            var delta = args.GetPosition(list) - selectedOrigin;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            dragged = null;
            var data = Data(item);
            data.SetData(ShelfDragFormat, item.Id.ToString("N"), false);
            DragDrop.DoDragDrop(list, data, DragDropEffects.Copy);
        };
        root.DragOver += OnDragOver;
        root.Drop += OnDrop;
        AnimateDropTarget(root);
        var status = UtilityUi.Text(string.Empty);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Insert(root.Children.Count - 1, status);
        additions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityShelfAddClipboard"), () =>
        {
            if (Clipboard.GetDataObject() is not { } data || ReadItem(data) is not { } item)
            {
                status.Text = "Clipboard has no supported files or text.";
                return;
            }
            Add(item);
            status.Text = read().ShelfItems.Any(entry => entry.Id == item.Id) ? "Added to Shelf." : "Could not save Shelf item.";
        }));
        additions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityShelfAddFiles"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
            if (dialog.ShowDialog(window) == true)
                AddPaths(dialog.FileNames);
        }));
        additions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityShelfAddFolder"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (dialog.ShowDialog(window) == true)
                AddPaths([dialog.FolderName]);
        }));
        void AddPaths(string[] paths)
        {
            if (CreateItem(null, paths) is not { } item)
                throw new InvalidOperationException("Choose up to 100 files or folders.");
            Add(item);
            status.Text = read().ShelfItems.Any(entry => entry.Id == item.Id) ? "Added to Shelf." : "Could not save Shelf item.";
        }
        void CopySelected()
        {
            if (list.SelectedItem is ShelfItem item)
                Clipboard.SetDataObject(Data(item), true);
        }
        void OpenSelected()
        {
            if (list.SelectedItem is not ShelfItem item)
                return;
            if (item.Files is { Length: 1 })
                UtilityUi.ShellOpen(item.Files[0]);
            else if (Uri.TryCreate(item.Text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                UtilityUi.ShellOpen(uri.AbsoluteUri);
        }
        var copyButton = UtilityUi.Button(Dako.ShellStrings.Text("Copy"), CopySelected);
        var openButton = UtilityUi.Button(Dako.ShellStrings.Text("CommandOpenApp"), OpenSelected);
        controls.Children.Add(copyButton);
        controls.Children.Add(openButton);
        list.PreviewKeyDown += (_, keys) =>
        {
            if (keys.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
                copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if (keys.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                openButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else
                return;
            keys.Handled = true;
        };
        var showFolder = UtilityUi.Button(Dako.ShellStrings.Text("UtilityShelfOpenContainingFolder"), () =>
        {
            if (list.SelectedItem is ShelfItem { Files: [var file] } &&
                Path.IsPathFullyQualified(file) && Path.GetDirectoryName(file) is { } directory && Directory.Exists(directory))
                UtilityUi.ShellOpen(directory);
        });
        showFolder.IsEnabled = false;
        list.SelectionChanged += (_, _) => showFolder.IsEnabled = list.SelectedItem is ShelfItem { Files.Length: 1 };
        controls.Children.Add(showFolder);
        controls.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityCommandShortcutsRemove"), () =>
        {
            if (list.SelectedItem is ShelfItem item)
            {
                var current = read();
                save(current with { ShelfItems = current.ShelfItems.Where(entry => entry.Id != item.Id).ToList() });
                if (read().ShelfItems.All(entry => entry.Id != item.Id))
                    RemoveOwnedScreenshot(item);
                Refresh();
            }
        }));
        return root;
    }

    internal static bool Matches(ShelfItem item, string query) =>
        query.Length == 0 || item.Text?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true
        || item.Files?.Any(path => path.Contains(query, StringComparison.CurrentCultureIgnoreCase)) == true;

    internal static bool MatchesType(ShelfItem item, int filter)
    {
        var link = Uri.TryCreate(item.Text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        return filter switch
        {
            1 => item.Files is { Length: > 0 } && !item.OwnsScreenshot,
            2 => link && item.Files is null,
            3 => item.Text is not null && item.Files is null && !link,
            4 => item.OwnsScreenshot,
            _ => true
        };
    }

    internal static ShelfItem? ReadItem(IDataObject data)
    {
        var files = ReadFormat(DataFormats.FileDrop, false) as string[];
        return CreateItem(null, files) ?? CreateItem(ReadFormat(DataFormats.UnicodeText, true) as string, null);

        object? ReadFormat(string format, bool convert)
        {
            try { return data.GetData(format, convert); }
            catch (Exception error) when (error is ExternalException or InvalidOperationException or NotSupportedException)
            {
                SettingsStore.Log(error);
                return null;
            }
        }
    }

    internal static void BindDropTarget(UIElement target, Func<ShelfFeature?> getShelf, Action<bool>? indicateCopy = null)
    {
        target.AllowDrop = true;
        target.DragOver += (_, args) =>
        {
            if (getShelf() is not null)
                OnDragOver(target, args);
            else
            {
                args.Effects = DragDropEffects.None;
                args.Handled = true;
            }
            indicateCopy?.Invoke(args.Effects == DragDropEffects.Copy);
        };
        target.DragLeave += (_, _) => indicateCopy?.Invoke(false);
        target.Drop += (_, args) =>
        {
            indicateCopy?.Invoke(false);
            if (getShelf() is { } shelf)
                shelf.OnDrop(target, args);
            else
            {
                args.Effects = DragDropEffects.None;
                args.Handled = true;
            }
        };
    }

    private static bool CanCopyDrop(DragEventArgs args) =>
        !args.Data.GetDataPresent(ShelfDragFormat, false) && (args.AllowedEffects & DragDropEffects.Copy) != 0;

    private static void OnDragOver(object sender, DragEventArgs args)
    {
        args.Effects = CanCopyDrop(args) &&
            (args.Data.GetDataPresent(DataFormats.FileDrop, false) || args.Data.GetDataPresent(DataFormats.UnicodeText))
            ? DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs args)
    {
        args.Effects = DragDropEffects.None;
        args.Handled = true;
        if (!CanCopyDrop(args) || ReadItem(args.Data) is not { } item)
            return;
        Add(item);
        if (read().ShelfItems.Any(entry => entry.Id == item.Id))
            args.Effects = DragDropEffects.Copy;
    }

    private static ShelfItem? CreateItem(string? text, string[]? files)
    {
        if (files is { Length: > 0 and <= 100 } &&
            files.All(path => !string.IsNullOrWhiteSpace(path)) && files.Sum(path => (long)path.Length) <= 65536)
            return new(Guid.NewGuid(), null, files);
        if (text is { Length: > 0 and <= 65536 })
            return new(Guid.NewGuid(), text, null);
        return null;
    }

    private void Add(ShelfItem item)
    {
        var settings = read();
        var items = settings.ShelfItems.Prepend(item).Take(50).ToList();
        save(settings with { ShelfItems = items });
        var remaining = read().ShelfItems.Select(entry => entry.Id).ToHashSet();
        foreach (var removed in settings.ShelfItems.Where(entry => !remaining.Contains(entry.Id)))
            RemoveOwnedScreenshot(removed);
        refresh?.Invoke();
    }

    private static string ScreenshotPath(Guid id) => Path.Combine(Screenshots, $"Screenshot-{id:N}.png");

    private static void RemoveOwnedScreenshot(ShelfItem item)
    {
        if (item.OwnsScreenshot && item.Files is [var file] && string.Equals(file, ScreenshotPath(item.Id), StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SettingsStore.Log(error); }
        }
    }

    private static DataObject Data(ShelfItem item)
    {
        var data = new DataObject();
        if (item.Files is { } files)
        {
            var paths = new StringCollection();
            paths.AddRange(files);
            data.SetFileDropList(paths);
        }
        else
            data.SetText(item.Text!);
        return data;
    }
}
