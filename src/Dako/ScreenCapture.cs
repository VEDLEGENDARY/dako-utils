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
    internal static BitmapSource Grab(Drawing.Rectangle pixels)
    {
        if (pixels.Width <= 0 || pixels.Height <= 0 || (long)pixels.Width * pixels.Height > 80_000_000)
            throw new ArgumentOutOfRangeException(nameof(pixels));
        using var bitmap = new Drawing.Bitmap(pixels.Width, pixels.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(pixels.Location, Drawing.Point.Empty, pixels.Size);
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
}
