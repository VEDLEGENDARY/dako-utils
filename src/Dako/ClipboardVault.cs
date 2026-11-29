using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Dako;

internal enum ClipKind { Text, Image, Files }

internal sealed record ClipboardItem(Guid Id, ClipKind Kind, string? Text, string[]? Files, byte[]? Image, DateTimeOffset Time, bool Pinned = false)
{
    internal string Preview => Kind switch
    {
        ClipKind.Text => Text is { Length: > 100 } ? Text[..100].ReplaceLineEndings(" ") + "…" : Text?.ReplaceLineEndings(" ") ?? "",
        ClipKind.Files => Files?.Length == 1 ? Path.GetFileName(Files[0]) : $"{Files?.Length ?? 0} files",
        _ => "Image"
    };

    internal bool Matches(ClipboardItem other) => Kind == other.Kind && Kind switch
    {
        ClipKind.Text => Text == other.Text,
        ClipKind.Files => Files!.SequenceEqual(other.Files!, StringComparer.OrdinalIgnoreCase),
        _ => Image!.AsSpan().SequenceEqual(other.Image)
    };
}

internal static class ClipboardVault
{
    internal const string Exclude = "ExcludeClipboardContentFromMonitorProcessing";
    private static readonly string VaultFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Program.AppName, "clipboard.bin");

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

    internal static BitmapImage Bitmap(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    internal static List<ClipboardItem> Load()
    {
        if (!File.Exists(VaultFile))
            return [];
        if (new FileInfo(VaultFile).Length > 32 * 1024 * 1024)
            throw new InvalidDataException("Clipboard vault exceeds its size limit.");
        return JsonSerializer.Deserialize<List<ClipboardItem>>(ProtectedData.Unprotect(File.ReadAllBytes(VaultFile), null,
            DataProtectionScope.CurrentUser)) ?? [];
    }

    internal static void Save(IEnumerable<ClipboardItem> entries)
    {
        var directory = Path.GetDirectoryName(VaultFile)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(entries), null, DataProtectionScope.CurrentUser));
            File.Move(temp, VaultFile, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string format);
    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);
}
