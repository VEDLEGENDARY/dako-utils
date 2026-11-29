using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Windows.Media.Ocr;
using ZXing;

namespace Dako;

internal static class ScreenCapture
{
    internal static BitmapSource Grab(Drawing.Rectangle pixels, bool showPointer = false)
    {
        if (pixels.Width <= 0 || pixels.Height <= 0 || (long)pixels.Width * pixels.Height > 80_000_000)
            throw new ArgumentOutOfRangeException(nameof(pixels));
        using var bitmap = new Drawing.Bitmap(pixels.Width, pixels.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(pixels.Location, Drawing.Point.Empty, pixels.Size);
            if (showPointer) DrawPointer(graphics, pixels);
        }
        var handle = bitmap.GetHbitmap();
        try
        {
            var result = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            result.Freeze();
            return result;
        }
        finally { DeleteObject(handle); }
    }

    private static void DrawPointer(Drawing.Graphics graphics, Drawing.Rectangle pixels)
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref cursor) || (cursor.Flags & 1) == 0 || !GetIconInfo(cursor.Cursor, out var icon))
            return;
        try
        {
            var dc = graphics.GetHdc();
            try
            {
                DrawIconEx(dc, cursor.X - pixels.X - icon.HotspotX, cursor.Y - pixels.Y - icon.HotspotY,
                    cursor.Cursor, 0, 0, 0, IntPtr.Zero, 3);
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        finally
        {
            if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
        }
    }

    internal static void WritePng(BitmapSource image, Stream destination)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(destination);
    }

    internal static string? ReadQr(BitmapSource bitmap)
    {
        var source = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var stride = checked(source.PixelWidth * 4);
        var bytes = new byte[checked(stride * source.PixelHeight)];
        source.CopyPixels(bytes, stride, 0);
        var read = new BarcodeReaderGeneric { AutoRotate = true };
        read.Options.PossibleFormats = [BarcodeFormat.QR_CODE];
        return read.Decode(bytes, source.PixelWidth, source.PixelHeight, RGBLuminanceSource.BitmapFormat.BGRA32)?.Text;
    }

    internal static async Task<string> ReadText(BitmapSource bitmap, Windows.Globalization.Language? language = null)
    {
        var engine = (language is null ? OcrEngine.TryCreateFromUserProfileLanguages() :
            OcrEngine.TryCreateFromLanguage(language)) ??
            throw new InvalidOperationException("Install a Windows OCR language pack to recognize text.");
        var max = OcrEngine.MaxImageDimension;
        if (Math.Max(bitmap.PixelWidth, bitmap.PixelHeight) > max)
        {
            var scale = (double)max / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            var horizontal = Math.Max(1, Math.Floor(bitmap.PixelWidth * scale)) / bitmap.PixelWidth;
            var vertical = Math.Max(1, Math.Floor(bitmap.PixelHeight * scale)) / bitmap.PixelHeight;
            bitmap = new TransformedBitmap(bitmap, new ScaleTransform(horizontal, vertical));
        }
        using var stream = new MemoryStream();
        WritePng(bitmap, stream);
        stream.Position = 0;
        using var random = System.IO.WindowsRuntimeStreamExtensions.AsRandomAccessStream(stream);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(random);
        using var image = await decoder.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(image);
        return string.Join(Environment.NewLine, result.Lines.Select(line => line.Text));
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr handle, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr cursor,
        int width, int height, int step, IntPtr brush, int flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        internal int Size, Flags;
        internal IntPtr Cursor;
        internal int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        internal int IsIcon, HotspotX, HotspotY;
        internal IntPtr Mask, Color;
    }
}
