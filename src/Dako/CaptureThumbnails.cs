using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;
using System.Windows.Media.Imaging;
using Dako.Icons;
using Dako.Material;
using Dako.Menus;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed class CaptureThumbnails
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);
    private readonly List<(Window Window, Forms.Screen Display)> cards = [];

    internal void Clear()
    {
        var windows = cards.Select(card => card.Window).ToArray();
        cards.Clear();
        foreach (var window in windows) window.Close();
    }

    internal void Show(BitmapSource image, string? path, Forms.Screen display, InputHookService? input, Action edit, System.Drawing.Rectangle? origin = null)
    {
        if (cards.Count == 3) cards[^1].Window.Close();
        var window = OverlayHost.Create(ShellStrings.Text("CapturePreviewTitle"), false, 160, 100);
        var menu = new MenuHost();
        var preview = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        var surface = new GlassSurface { CornerRadius = new CornerRadius(12), Child = preview, Padding = new Thickness(4) };
        var editLabel = ShellStrings.Text("CaptureEditScreenshot");
        var dismissLabel = ShellStrings.Text("CaptureDismissPreview");
        var open = new Button
        {
            Style = OverlayHost.ShellStyle("ShellButton"),
            Content = new Image { Source = image, Stretch = Stretch.Uniform },
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            ToolTip = editLabel
        };
        open.SetResourceReference(Control.BackgroundProperty, "Glass.PlateSolid");
        AutomationProperties.SetName(open, editLabel);
        preview.Children.Add(open);
        var close = new Button
        {
            Style = OverlayHost.ShellStyle("ShellButton"),
            Content = IconRegistry.Create(Icon.Close, 12),
            Width = 24,
            Height = 24,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = dismissLabel
        };
        close.SetResourceReference(Control.BorderBrushProperty, "Separator");
        close.SetResourceReference(Control.BorderThicknessProperty, "Focus.Thickness");
        AutomationProperties.SetName(close, dismissLabel);
        close.Click += (_, _) => window.Close();
        preview.Children.Add(close);

        IDisposable? expiry = null;
        var elapsed = new Stopwatch();
        var remaining = Lifetime;
        var swipe = new TranslateTransform();
        open.RenderTransform = swipe;
        Point? start = null;
        bool dragging = false;
        bool closed = false;

        void Pause()
        {
            expiry?.Dispose();
            expiry = null;
            remaining -= elapsed.Elapsed;
            elapsed.Reset();
        }

        void Resume()
        {
            if (closed || surface.IsMouseOver || dragging || menu.IsOpen || expiry is not null) return;
            elapsed.Start();
            var delay = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
            expiry = UiScheduler.Current.After(window.Dispatcher, delay, () =>
            {
                Pause();
                if (!closed && remaining <= TimeSpan.Zero && !menu.IsOpen && !surface.IsMouseOver && !dragging)
                    window.Close();
                else
                    Resume();
            });
        }

        menu.Closed += Resume;
        surface.MouseEnter += (_, _) => Pause();
        surface.MouseLeave += (_, _) => Resume();
        open.Click += (_, _) => OpenEditor();
        open.PreviewMouseLeftButtonDown += (_, args) => start = args.GetPosition(surface);
        open.PreviewMouseMove += (_, args) =>
        {
            if (start is not { } origin || args.LeftButton != MouseButtonState.Pressed || dragging)
                return;
            var travel = args.GetPosition(surface) - origin;
            if (travel.X >= 0 && Math.Abs(travel.Y) < 20)
            {
                swipe.X = travel.X;
                return;
            }
            if (Math.Abs(travel.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(travel.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            start = null;
            swipe.X = 0;
            dragging = true;
            Pause();
            open.ReleaseMouseCapture();
            args.Handled = true;
            try
            {
                if (path is null || !File.Exists(path))
                    path = CaptureFiles.Save(image, CaptureDestination.Pictures);
                DragDrop.DoDragDrop(open, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
            }
            catch (Exception error) { Report(error); }
            finally { dragging = false; Resume(); }
        };
        open.PreviewMouseLeftButtonUp += (_, args) =>
        {
            start = null;
            var distance = swipe.X;
            swipe.X = 0;
            if (distance < 12) return;
            open.ReleaseMouseCapture();
            args.Handled = true;
            if (distance >= 40) window.Close();
        };
        open.LostMouseCapture += (_, _) => { start = null; swipe.X = 0; };
        surface.MouseRightButtonUp += (_, args) =>
        {
            Pause();
            menu.Show(surface,
            [
                new(ShellStrings.Text("CapturePreviewCopy"), Invoke: () => Perform(() => Clipboard.SetImage(image))),
                new(ShellStrings.Text("CapturePreviewSave"), Invoke: () => Perform(SaveAs)),
                new(ShellStrings.Text("CapturePreviewEdit"), Invoke: OpenEditor),
                MenuEntry.Separator,
                new(ShellStrings.Text("CapturePreviewDelete"), Invoke: () => Perform(() =>
                {
                    if (path is not null && File.Exists(path))
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    window.Close();
                }))
            ], input);
            Resume();
            args.Handled = true;
        };

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Content = surface;
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 12);
        OverlayHost.ExcludeFromCapture(window);
        window.DpiChanged += (_, _) => Arrange(display);
        window.Closed += (_, _) =>
        {
            closed = true;
            Pause();
            menu.Closed -= Resume;
            menu.Dispose();
            cards.RemoveAll(card => card.Window == window);
            Arrange(display);
        };
        cards.Insert(0, (window, display));
        Arrange(display);
        if (origin is null) MotionEffects.Enter(surface);
        if (origin is null && Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
        {
            var slide = Offset(surface);
            MotionEffects.Apply(slide, TranslateTransform.XProperty, SpringAnimation.Bake(Tokens.Glide, 40, 0));
        }
        window.Show();
        Arrange(display);
        if (origin is { } captured && !CaptureFlight.Play(image, captured, window, surface)) MotionEffects.Enter(surface);
        Resume();

        void OpenEditor()
        {
            window.Close();
            edit();
        }

        void SaveAs()
        {
            var save = new Microsoft.Win32.SaveFileDialog
            {
                FileName = path is null ? CaptureFiles.NewFileName() : Path.GetFileName(path),
                Filter = ShellStrings.Text("CapturePngImage") + "|*.png",
                DefaultExt = ".png"
            };
            if (save.ShowDialog() != true) return;
            using var output = File.Create(save.FileName);
            ScreenCapture.WritePng(image, output);
        }

        void Perform(Action action)
        {
            Pause();
            try { action(); }
            catch (Exception error) { Report(error); }
            finally { Resume(); }
        }

        static void Report(Exception error)
        {
            SettingsStore.Log(error);
            DakoDialogs.Show(error.Message, ShellStrings.Text("CapturePreviewTitle"));
        }
    }

    private static TranslateTransform Offset(FrameworkElement surface)
    {
        if (surface.RenderTransform is TranslateTransform offset) return offset;
        var created = new TranslateTransform();
        surface.RenderTransform = created;
        return created;
    }

    private bool arranging;

    private void Arrange(Forms.Screen display)
    {
        if (arranging) return;
        arranging = true;
        try
        {
            int position = 0;
            foreach (var (window, screen) in cards)
            {
                if (screen.DeviceName != display.DeviceName) continue;
                var work = display.WorkingArea;
                var dpi = VisualTreeHelper.GetDpi(window);
                var before = window.IsVisible && window.Content is FrameworkElement visible ? visible.PointToScreen(new Point()) : (Point?)null;
                OverlayHost.Position(window, work, false,
                    center: work.Right - (int)Math.Round(96 * dpi.DpiScaleX),
                    gap: (int)Math.Round((16 + position * 108) * dpi.DpiScaleY));
                if (before is { } origin && window.Content is FrameworkElement surface &&
                    Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
                {
                    var after = surface.PointToScreen(new Point());
                    double dy = (origin.Y - after.Y) / dpi.DpiScaleY;
                    if (Math.Abs(dy) > .1)
                    {
                        var offset = Offset(surface);
                        MotionEffects.Apply(offset, TranslateTransform.YProperty, SpringAnimation.Bake(Tokens.Glide, offset.Y + dy, 0));
                    }
                }
                position++;
            }
        }
        finally { arranging = false; }
    }
}

internal static class CaptureFiles
{
    internal static string NewFileName() => $"Screenshot {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.png";

    internal static string Save(BitmapSource image, CaptureDestination destination)
    {
        var folder = Environment.GetFolderPath(destination switch
        {
            CaptureDestination.Desktop => Environment.SpecialFolder.DesktopDirectory,
            CaptureDestination.Documents => Environment.SpecialFolder.MyDocuments,
            _ => Environment.SpecialFolder.MyPictures
        });
        if (string.IsNullOrEmpty(folder))
            throw new IOException(ShellStrings.Text("CaptureFolderUnavailable"));
        if (destination == CaptureDestination.Pictures)
            folder = Path.Combine(folder, "Screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, NewFileName());
        if (File.Exists(path))
            path = Path.Combine(folder, $"Screenshot {Guid.NewGuid():N}.png");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                ScreenCapture.WritePng(image, stream);
            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return path;
    }
}
