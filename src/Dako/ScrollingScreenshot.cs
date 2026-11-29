using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dako;

internal enum StitchResult { Added, Unchanged, NoOverlap, Limit }

internal sealed class ScrollingScreenshot
{
    private const int MaxPixels = 40_000_000;
    private readonly List<(BitmapSource Image, int Top)> tiles = [];
    private uint[] previous;

    internal ScrollingScreenshot(BitmapSource initial)
    {
        var frame = Convert(initial);
        tiles.Add((frame, 0));
        Width = frame.PixelWidth;
        Height = frame.PixelHeight;
        previous = Fingerprints(frame);
    }

    internal int Width { get; }
    internal int Height { get; private set; }
    internal int Count => tiles.Count;

    internal StitchResult Append(BitmapSource image)
    {
        if (image.PixelWidth != Width || image.PixelHeight != previous.Length)
            return StitchResult.NoOverlap;

        var frame = Convert(image);
        var next = Fingerprints(frame);
        if (previous.AsSpan().SequenceEqual(next))
            return StitchResult.Unchanged;

        var overlap = FindOverlap(previous, next);
        if (overlap == 0)
            return StitchResult.NoOverlap;

        var extra = frame.PixelHeight - overlap;
        if (tiles.Count >= 64 || Height + extra > 16_000 || (long)Width * (Height + extra) > MaxPixels)
            return StitchResult.Limit;

        // Keep only the newly exposed rows so long captures don't retain full views.
        var stride = checked(Width * 4);
        var pixels = new byte[checked(stride * extra)];
        frame.CopyPixels(new Int32Rect(0, overlap, Width, extra), pixels, stride, 0);
        var tile = BitmapSource.Create(Width, extra, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        tile.Freeze();
        tiles.Add((tile, Height));
        Height += extra;
        previous = next;
        return StitchResult.Added;
    }

    internal BitmapSource Render()
    {
        var image = new WriteableBitmap(Width, Height, 96, 96, PixelFormats.Bgr32, null);
        var stride = checked(Width * 4);
        foreach (var (tile, top) in tiles)
        {
            var pixels = new byte[checked(stride * tile.PixelHeight)];
            tile.CopyPixels(pixels, stride, 0);
            image.WritePixels(new Int32Rect(0, top, Width, tile.PixelHeight), pixels, stride, 0);
        }
        image.Freeze();
        return image;
    }

    private static BitmapSource Convert(BitmapSource image) =>
        image.Format == PixelFormats.Bgr32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);

    private static uint[] Fingerprints(BitmapSource image)
    {
        var stride = checked(image.PixelWidth * 4);
        var pixels = new byte[checked(stride * image.PixelHeight)];
        image.CopyPixels(pixels, stride, 0);
        var rows = new uint[image.PixelHeight];
        var inset = Math.Min(8, image.PixelWidth / 8);
        var span = image.PixelWidth - inset * 2;
        var count = Math.Min(96, span);
        for (var y = 0; y < rows.Length; y++)
        {
            uint hash = 2166136261;
            for (var i = 0; i < count; i++)
            {
                var offset = y * stride + (inset + i * span / count) * 4;
                hash = unchecked((hash ^ pixels[offset]) * 16777619);
                hash = unchecked((hash ^ pixels[offset + 1]) * 16777619);
                hash = unchecked((hash ^ pixels[offset + 2]) * 16777619);
            }
            rows[y] = hash;
        }
        return rows;
    }

    private static int FindOverlap(uint[] previous, uint[] next)
    {
        // The prefix table locates all leading rows of the new view that match the
        // trailing rows of the last view, including shorter periodic matches.
        var prefix = new int[next.Length];
        for (int i = 1, matched = 0; i < next.Length; i++)
        {
            while (matched > 0 && next[matched] != next[i])
                matched = prefix[matched - 1];
            if (next[matched] == next[i])
                matched++;
            prefix[i] = matched;
        }

        var overlap = 0;
        foreach (var row in previous)
        {
            while (overlap > 0 && (overlap == next.Length || next[overlap] != row))
                overlap = prefix[overlap - 1];
            if (next[overlap] == row)
                overlap++;
        }

        var best = 0;
        var minimum = Math.Min(40, next.Length / 2);
        for (var length = overlap; length >= Math.Max(8, minimum); length = prefix[length - 1])
        {
            var distinct = new HashSet<uint>();
            for (var i = 0; i < length && distinct.Count < 6; i++)
                distinct.Add(next[i]);
            if (distinct.Count < 6)
                continue;
            if (best != 0)
                return 0;
            best = length;
        }

        return best;
    }
}
