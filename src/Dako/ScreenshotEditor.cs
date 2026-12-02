using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Dako;

internal static class ScreenshotEditor
{
    private sealed record EditState(BitmapSource Source, StrokeCollection Strokes, Rectangle[] Redactions,
        (string Watermark, int Background)? Styling);

    internal static FrameworkElement Build(Window window, BitmapSource screenshot, Action<BitmapSource> pin,
        Action<BitmapSource>? sendToShelf, IScreenshotShareProvider? sharing = null)
    {
        var root = new DockPanel { Margin = new Thickness(12) };
        var toolbar = new WrapPanel();
        var dimensions = UtilityUi.Text(string.Empty);
        DockPanel.SetDock(dimensions, Dock.Bottom);
        var watermarkText = new TextBox { Width = 175, Margin = new Thickness(4), MaxLength = 80, ToolTip = "Watermark text" };
        System.Windows.Automation.AutomationProperties.SetName(watermarkText, "Watermark text");
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        root.Children.Add(dimensions);
        var ink = new InkCanvas
        {
            Width = screenshot.PixelWidth, Height = screenshot.PixelHeight,
            Background = new ImageBrush(screenshot) { Stretch = Stretch.Fill },
            DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.Gold, Width = 6, Height = 6, FitToCurve = true }
        };
        var frame = new Border { Child = ink };
        var view = new Viewbox { Child = frame, Stretch = Stretch.Uniform };
        root.Children.Add(view);
        var background = new ComboBox
        {
            ItemsSource = new[] { "No background", "Slate background", "Light background", "Blue gradient" },
            SelectedIndex = 0, Margin = new Thickness(4)
        };
        System.Windows.Automation.AutomationProperties.SetName(background, "Screenshot background");
        void UpdateFrame()
        {
            frame.Background = background.SelectedIndex switch
            {
                1 => new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                2 => new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                3 => new LinearGradientBrush(Color.FromRgb(79, 70, 229), Color.FromRgb(14, 165, 233), 45),
                _ => null
            };
            var padding = frame.Background is null ? 0 : Math.Clamp(Math.Round(Math.Min(ink.Width, ink.Height) / 12), 8, 80);
            frame.Padding = new Thickness(padding);
            dimensions.Text = $"Export size  {ink.Width + 2 * padding:0} × {ink.Height + 2 * padding:0} px";
        }
        background.SelectionChanged += (_, _) => UpdateFrame();
        var watermark = new TextBlock
        {
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
            FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        void UpdateWatermark()
        {
            watermark.Text = watermarkText.Text.Trim();
            watermark.Visibility = watermark.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            watermark.MaxWidth = Math.Max(1, ink.Width - 12);
            watermark.FontSize = Math.Clamp(Math.Min(ink.Width / 24, ink.Height / 8), 5, 72);
            watermark.Padding = new Thickness(watermark.FontSize / 3);
            InkCanvas.SetRight(watermark, Math.Min(10, ink.Width / 16));
            InkCanvas.SetBottom(watermark, Math.Min(10, ink.Height / 16));
            System.Windows.Controls.Panel.SetZIndex(watermark, 1);
        }
        ink.Children.Add(watermark);
        UpdateFrame();
        watermarkText.TextChanged += (_, _) => UpdateWatermark();

        var tool = Tool.Pen;
        var history = new List<EditState>();
        var sourceImage = screenshot;
        var previousStrokes = ink.Strokes.Clone();
        var applyingEdit = false;
        Button? undo = null;
        Point? origin = null;
        Rectangle? mask = null;
        ink.MouseLeftButtonDown += (_, args) =>
        {
            if (tool is not (Tool.Redact or Tool.Crop))
                return;
            origin = Constrain(args.GetPosition(ink));
            mask = tool == Tool.Redact
                ? new Rectangle { Fill = Brushes.Black, IsHitTestVisible = false }
                : new Rectangle { Stroke = Brushes.DeepSkyBlue, StrokeThickness = 2, IsHitTestVisible = false };
            InkCanvas.SetLeft(mask, origin.Value.X);
            InkCanvas.SetTop(mask, origin.Value.Y);
            ink.Children.Add(mask);
            ink.CaptureMouse();
        };
        ink.MouseMove += (_, args) =>
        {
            if (origin is not { } start || mask is null)
                return;
            var next = Constrain(args.GetPosition(ink));
            InkCanvas.SetLeft(mask, Math.Min(start.X, next.X));
            InkCanvas.SetTop(mask, Math.Min(start.Y, next.Y));
            mask.Width = Math.Abs(start.X - next.X);
            mask.Height = Math.Abs(start.Y - next.Y);
        };
        ink.MouseLeftButtonUp += (_, args) =>
        {
            if (tool == Tool.Redact && origin is { } redactionStart && mask is not null)
            {
                var point = Constrain(args.GetPosition(ink));
                InkCanvas.SetLeft(mask, Math.Min(redactionStart.X, point.X));
                InkCanvas.SetTop(mask, Math.Min(redactionStart.Y, point.Y));
                mask.Width = Math.Abs(redactionStart.X - point.X);
                mask.Height = Math.Abs(redactionStart.Y - point.Y);
                if (mask.Width > 0 && mask.Height > 0)
                    Remember(previousStrokes, mask);
                else
                    ink.Children.Remove(mask);
            }
            if (tool == Tool.Crop && origin is { } start && mask is not null)
            {
                ink.Children.Remove(mask);
                var next = Constrain(args.GetPosition(ink));
                var x = (int)Math.Floor(Math.Min(next.X, start.X));
                var y = (int)Math.Floor(Math.Min(next.Y, start.Y));
                var right = (int)Math.Ceiling(Math.Max(next.X, start.X));
                var bottom = (int)Math.Ceiling(Math.Max(next.Y, start.Y));
                if (right - x >= 2 && bottom - y >= 2)
                {
                    Remember(previousStrokes);
                    watermark.Visibility = Visibility.Collapsed;
                    var cropped = new CroppedBitmap(Render(ink, (int)ink.Width, (int)ink.Height), new Int32Rect(x, y, right - x, bottom - y));
                    cropped.Freeze();
                    ReplaceImage(cropped);
                }
            }
            origin = null;
            mask = null;
            ink.ReleaseMouseCapture();
        };
        ink.LostMouseCapture += (_, _) =>
        {
            if (mask is not null)
                ink.Children.Remove(mask);
            origin = null;
            mask = null;
        };

        Point Constrain(Point point) => new(Math.Clamp(point.X, 0, ink.Width), Math.Clamp(point.Y, 0, ink.Height));

        void ReplaceImage(BitmapSource source)
        {
            applyingEdit = true;
            try { ink.Strokes.Clear(); }
            finally { applyingEdit = false; }
            previousStrokes = ink.Strokes.Clone();
            ink.Children.Clear();
            sourceImage = source;
            ink.Background = new ImageBrush(source) { Stretch = Stretch.Fill };
            ink.Width = source.PixelWidth;
            ink.Height = source.PixelHeight;
            ink.Children.Add(watermark);
            UpdateWatermark();
            UpdateFrame();
        }

        void Remember(StrokeCollection strokes, Rectangle? exclude = null, bool rememberStyling = false)
        {
            history.Add(new(sourceImage, strokes, ink.Children.OfType<Rectangle>()
                .Where(rectangle => rectangle != exclude).ToArray(),
                rememberStyling ? (watermarkText.Text, background.SelectedIndex) : null));
            if (history.Count > 10)
                history.RemoveAt(0);
            if (undo is not null)
                undo.IsEnabled = true;
        }

        void Undo()
        {
            if (history.Count == 0)
                return;
            var state = history[^1];
            history.RemoveAt(history.Count - 1);
            ReplaceImage(state.Source);
            applyingEdit = true;
            try { ink.Strokes.Add(state.Strokes.Clone()); }
            finally { applyingEdit = false; }
            previousStrokes = ink.Strokes.Clone();
            foreach (var rectangle in state.Redactions)
                ink.Children.Add(rectangle);
            if (state.Styling is { } styling)
            {
                watermarkText.Text = styling.Watermark;
                background.SelectedIndex = styling.Background;
            }
            undo!.IsEnabled = history.Count > 0;
        }

        BitmapSource Render(FrameworkElement visual, int width, int height)
        {
            frame.UpdateLayout();
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return image;
        }
        BitmapSource Flatten() => Render(frame, (int)(ink.Width + frame.Padding.Left + frame.Padding.Right),
            (int)(ink.Height + frame.Padding.Top + frame.Padding.Bottom));
        void Use(Tool selected, InkCanvasEditingMode mode)
        {
            tool = selected;
            ink.DefaultDrawingAttributes.IsHighlighter = selected == Tool.Highlight;
            ink.EditingMode = mode;
            ink.Cursor = tool is Tool.Crop or Tool.Redact ? System.Windows.Input.Cursors.Cross : null;
        }
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorPen"), () => Use(Tool.Pen, InkCanvasEditingMode.Ink)));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorHighlighter"), () => Use(Tool.Highlight, InkCanvasEditingMode.Ink)));
        var widths = new[] { 3d, 6d, 12d, 24d };
        var width = new ComboBox { ItemsSource = new[] { "Fine stroke", "Medium stroke", "Wide stroke", "Extra-wide stroke" },
            SelectedIndex = 1, Margin = new Thickness(4) };
        System.Windows.Automation.AutomationProperties.SetName(width, "Stroke width");
        width.SelectionChanged += (_, _) =>
        {
            if (width.SelectedIndex >= 0)
                ink.DefaultDrawingAttributes.Width = ink.DefaultDrawingAttributes.Height = widths[width.SelectedIndex];
        };
        toolbar.Children.Add(width);
        var penColors = new[] { Colors.Gold, Colors.Red, Colors.DeepSkyBlue, Colors.LimeGreen, Colors.Black, Colors.White };
        var pen = new ComboBox { ItemsSource = new[] { "Gold", "Red", "Blue", "Green", "Black", "White" },
            SelectedIndex = 0, Margin = new Thickness(4) };
        System.Windows.Automation.AutomationProperties.SetName(pen, "Pen color");
        pen.SelectionChanged += (_, _) =>
        {
            if (pen.SelectedIndex >= 0)
            {
                ink.DefaultDrawingAttributes.Color = penColors[pen.SelectedIndex];
                Use(Tool.Pen, InkCanvasEditingMode.Ink);
            }
        };
        toolbar.Children.Add(pen);
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorRedact"), () => Use(Tool.Redact, InkCanvasEditingMode.None)));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorCrop"), () => Use(Tool.Crop, InkCanvasEditingMode.None)));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorEraseInk"), () => Use(Tool.Erase, InkCanvasEditingMode.EraseByStroke)));
        undo = UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorUndoEdit"), Undo);
        undo.IsEnabled = false;
        ink.Strokes.StrokesChanged += (_, _) =>
        {
            if (!applyingEdit)
            {
                Remember(previousStrokes, mask);
                previousStrokes = ink.Strokes.Clone();
            }
        };
        toolbar.Children.Add(undo);
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.Z &&
                System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control &&
                !watermarkText.IsKeyboardFocusWithin && history.Count > 0)
            {
                Undo();
                args.Handled = true;
            }
        };
        void TransformImage(Transform transform)
        {
            Remember(previousStrokes);
            watermark.Visibility = Visibility.Collapsed;
            try
            {
                var pixels = Render(ink, (int)ink.Width, (int)ink.Height);
                var result = new TransformedBitmap(pixels, transform);
                result.Freeze();
                ReplaceImage(result);
            }
            finally { UpdateWatermark(); }
        }
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorRotateLeft"), () => TransformImage(new RotateTransform(270))));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorRotateRight"), () => TransformImage(new RotateTransform(90))));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorFlipHorizontal"), () => TransformImage(new ScaleTransform(-1, 1))));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorFlipVertical"), () => TransformImage(new ScaleTransform(1, -1))));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorResetEdits"), () =>
        {
            Remember(previousStrokes, rememberStyling: true);
            watermarkText.Clear();
            background.SelectedIndex = 0;
            pen.SelectedIndex = 0;
            width.SelectedIndex = 1;
            Use(Tool.Pen, InkCanvasEditingMode.Ink);
            ReplaceImage(screenshot);
        }));
        toolbar.Children.Add(watermarkText);
        toolbar.Children.Add(background);
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("Copy"), () => Clipboard.SetImage(Flatten())));
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorPin"), () => pin(Flatten())));
        if (sendToShelf is not null)
            toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("ClipboardSendToShelf"), () => sendToShelf(Flatten())));
        if (sharing is not null)
        {
            var share = new Button { Content = "Create expiring link…", Margin = new Thickness(3), Padding = new Thickness(8, 4, 8, 4) };
            share.Style = OverlayHost.ShellStyle("ShellButton");
            CancellationTokenSource? upload = null;
            Window? linkWindow = null;
            window.Closed += (_, _) =>
            {
                upload?.Cancel();
                linkWindow?.Close();
            };
            share.Click += async (_, _) =>
            {
                if (upload is not null)
                {
                    upload.Cancel();
                    return;
                }
                if (MessageBox.Show(window,
                    $"Upload the edited screenshot to {sharing.Host} and request a link that expires in one hour?",
                    "Create expiring link", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                using var cancellation = new CancellationTokenSource();
                upload = cancellation;
                share.Content = "Cancel upload";
                try
                {
                    var image = Flatten();
                    using var png = new MemoryStream();
                    await System.Threading.Tasks.Task.Run(() => ScreenCapture.WritePng(image, png), cancellation.Token);
                    png.Position = 0;
                    cancellation.Token.ThrowIfCancellationRequested();
                    var url = await sharing.CreateLink(png, TimeSpan.FromHours(1), cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    linkWindow?.Close();
                    UtilityUi.Show(null, Dako.ShellStrings.Text("UtilityScreenshotEditorExpiringScreenshotLink"), 460, 125, _ =>
                    {
                        var content = new StackPanel { Margin = new Thickness(12) };
                        content.Children.Add(new TextBox { Text = url.AbsoluteUri, IsReadOnly = true });
                        content.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorCopyLink"), () => Clipboard.SetText(url.AbsoluteUri)));
                        return content;
                    }, result => linkWindow = result);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception)
                {
                    if (window.IsVisible)
                        MessageBox.Show(window, "The share provider could not create an expiring link.", "Create expiring link");
                }
                finally
                {
                    upload = null;
                    share.Content = "Create expiring link…";
                }
            };
            toolbar.Children.Add(share);
        }
        toolbar.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityScreenshotEditorSavePNG"), () =>
        {
            var save = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PNG image (*.png)|*.png", FileName = $"Screenshot {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png"
            };
            if (save.ShowDialog(window) == true)
            {
                using var file = File.Create(save.FileName);
                ScreenCapture.WritePng(Flatten(), file);
            }
        }));
        return root;
    }

    private enum Tool { Pen, Highlight, Redact, Crop, Erase }
}
