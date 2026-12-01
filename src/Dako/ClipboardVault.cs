using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Dako;

internal enum ClipKind { Text, Image, Files }

internal sealed record ClipboardItem(Guid Id, ClipKind Kind, string? Text, string[]? Files, byte[]? Image, DateTimeOffset Time, bool Pinned = false)
{
    internal string Preview => Kind switch
    {
        ClipKind.Text => Text is { Length: > 100 } ? Text[..100].ReplaceLineEndings(" ") + "…" : Text?.ReplaceLineEndings(" ") ?? "",
        ClipKind.Files => Files?.Length == 1 ? Path.GetFileName(Files[0]) : string.Format(ShellStrings.Text("ClipboardFileCount"), Files?.Length ?? 0),
        _ => KindLabel(Kind)
    };

    internal static string KindLabel(ClipKind kind) => ShellStrings.Text(kind switch
    {
        ClipKind.Text => "ClipboardText",
        ClipKind.Files => "ClipboardFiles",
        _ => "ClipboardImage"
    });

    internal string Hash { get; init; } = string.Empty;
    internal int ImageLength { get; init; }
    [JsonIgnore]
    public BitmapSource? Thumbnail { get; init; }

    internal ClipboardItem WithHash()
    {
        var data = Kind switch
        {
            ClipKind.Text => Encoding.Unicode.GetBytes(Text!),
            ClipKind.Files => Encoding.Unicode.GetBytes(string.Join('\0', Files!.Select(path => path.ToUpperInvariant()))),
            _ => Image!
        };
        return this with { Hash = $"{(int)Kind}:{Convert.ToHexString(SHA256.HashData(data))}",
            ImageLength = Image?.Length ?? 0, Thumbnail = Kind == ClipKind.Image ? ClipboardVault.Bitmap(Image!, 96) : null };
    }
}

internal static class ClipboardVault
{
    internal const string Exclude = "ExcludeClipboardContentFromMonitorProcessing";
    internal static ClipboardItem? Capture()
    {
        if (IsClipboardFormatAvailable(RegisterClipboardFormat(Exclude)))
            return null;

        var data = Clipboard.GetDataObject();
        if (data is null || data.GetDataPresent(Exclude, false))
            return null;
        var time = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        if (data.GetDataPresent(DataFormats.FileDrop, false) && data.GetData(DataFormats.FileDrop, false) is string[] files
            && files.Length is > 0 and <= 100 && files.Sum(file => file.Length) <= 65_536)
            return new(id, ClipKind.Files, null, files, null, time);
        if (data.GetDataPresent(DataFormats.UnicodeText, false) && data.GetData(DataFormats.UnicodeText, false) is string text
            && text.Length is > 0 and <= 65_536)
            return new(id, ClipKind.Text, text, null, null, time);
        if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap
            && (long)bitmap.PixelWidth * bitmap.PixelHeight <= 8_000_000)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            if (stream.Length <= 2 * 1024 * 1024)
                return new(id, ClipKind.Image, null, null, stream.ToArray(), time);
        }
        return null;
    }

    internal static void Copy(ClipboardItem item)
    {
        var data = new DataObject();
        data.SetData(Exclude, new MemoryStream([1]), false);
        switch (item.Kind)
        {
            case ClipKind.Text: data.SetText(item.Text!); break;
            case ClipKind.Files:
                var paths = new StringCollection();
                paths.AddRange(item.Files!);
                data.SetFileDropList(paths);
                break;
            case ClipKind.Image: data.SetImage(Bitmap(item.Image!)); break;
        }
        Clipboard.SetDataObject(data, true);
    }

    internal static BitmapImage Bitmap(byte[] bytes, int width = 0)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        if (width > 0)
            bitmap.DecodePixelWidth = width;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string format);
    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);
}
