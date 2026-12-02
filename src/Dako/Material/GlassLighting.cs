using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dako.Material;

internal enum Elevation { Resting, Raised, Floating }

internal static class GlassLighting
{
    private const int Slice = 12;
    internal const byte AccentGlowAlpha = 104;
    internal static readonly Color SheenColor = AlphaWhite(12);
    private static readonly ImageSource[][] Shadows =
        [Shadow(.17, 2.5), Shadow(.25, 4), Shadow(.34, 5.5)];
    internal static readonly Brush Grain = MakeGrain();
    internal static readonly Brush Rim = MakeRim();

    internal static void DrawShadow(DrawingContext context, Rect bounds, Elevation elevation)
    {
        double edge = Math.Min(Slice, Math.Min(bounds.Width, bounds.Height) / 2);
        var x = new[] { bounds.Left - edge, bounds.Left + edge, bounds.Right - edge, bounds.Right + edge };
        var y = new[] { bounds.Top - edge + 2, bounds.Top + edge + 2, bounds.Bottom - edge + 2, bounds.Bottom + edge + 2 };
        var tiles = Shadows[(int)elevation];
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
                if (row != 1 || col != 1)
                    context.DrawImage(tiles[row * 3 + col], new Rect(new Point(x[col], y[row]), new Point(x[col + 1], y[row + 1])));
    }

    internal static RadialGradientBrush Glow(Color color)
    {
        var glow = new RadialGradientBrush
        {
            GradientStops =
            [
                new GradientStop(color, 0),
                new GradientStop(color with { A = 0 }, 1)
            ]
        };
        return glow;
    }

    private static ImageSource[] Shadow(double opacity, double spread)
    {
        const int size = 3 * Slice;
        byte[] pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = Math.Max(0, Math.Abs(x - (size - 1) / 2d) - Slice / 2d);
                double dy = Math.Max(0, Math.Abs(y - (size - 1) / 2d) - Slice / 2d);
                pixels[(y * size + x) * 4 + 3] = (byte)(255 * opacity * Math.Exp(-(dx * dx + dy * dy) / (2 * spread * spread)));
            }
        }
        var source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        source.Freeze();
        var tiles = new ImageSource[9];
        for (var i = 0; i < tiles.Length; i++)
        {
            var tile = new CroppedBitmap(source, new Int32Rect(i % 3 * Slice, i / 3 * Slice, Slice, Slice));
            tile.Freeze();
            tiles[i] = tile;
        }
        return tiles;
    }

    private static Brush MakeGrain()
    {
        const int side = 32;
        var random = new Random(7321);
        var pixels = new byte[side * side * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte shade = random.Next(2) == 0 ? (byte)0 : (byte)255;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = shade;
            pixels[i + 3] = (byte)random.Next(1, 13);
        }
        var tile = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        tile.Freeze();
        var brush = new ImageBrush(tile)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, side, side), ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private static Color AlphaWhite(byte alpha) => Colors.White with { A = alpha };

    private static Brush MakeRim()
    {
        var brush = new LinearGradientBrush(AlphaWhite(66), Colors.Transparent, 90)
        {
            EndPoint = new Point(.5, .32)
        };
        brush.Freeze();
        return brush;
    }
}
