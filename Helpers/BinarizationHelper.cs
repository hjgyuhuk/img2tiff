using SkiaSharp;
using img2tiff.Models;

namespace img2tiff.Helpers;

public static class BinarizationHelper
{
    public static byte[] ToGrayscale(SKBitmap source)
    {
        var width = source.Width;
        var height = source.Height;
        var gray = new byte[width * height];

        using var grayBitmap = new SKBitmap(width, height, SKColorType.Gray8, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(grayBitmap);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(source, 0, 0);

        var span = grayBitmap.GetPixelSpan();
        for (var i = 0; i < span.Length; i++)
        {
            gray[i] = span[i];
        }

        return gray;
    }

    public static bool IsForeground(byte[] raster, int stride, int x, int y)
    {
        return (raster[y * stride + (x >> 3)] & (1 << (7 - (x & 7)))) != 0;
    }

    public static List<Component> FindForegroundComponents(
        byte[] raster, int width, int height, int stride)
    {
        var visited = new System.Collections.BitArray(width * height);
        var components = new List<Component>();

        var queue = new Queue<(int x, int y)>();

        static int BitMask(int x) => 1 << (7 - (x & 7));

        bool IsForeground(int x, int y)
            => (raster[y * stride + (x >> 3)] & BitMask(x)) != 0;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pos = y * width + x;
                if (visited[pos] || !IsForeground(x, y))
                    continue;

                queue.Clear();
                queue.Enqueue((x, y));
                visited[pos] = true;

                var minX = x;
                var maxX = x;
                var minY = y;
                var maxY = y;
                var area = 0;

                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();

                    area++;
                    if (cx < minX) minX = cx;
                    if (cy < minY) minY = cy;
                    if (cx > maxX) maxX = cx;
                    if (cy > maxY) maxY = cy;

                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            if ((dx | dy) == 0) continue;

                            var nx = cx + dx;
                            var ny = cy + dy;

                            if ((uint)nx >= (uint)width || (uint)ny >= (uint)height)
                                continue;

                            var nPos = ny * width + nx;
                            if (visited[nPos] || !IsForeground(nx, ny))
                                continue;

                            visited[nPos] = true;
                            queue.Enqueue((nx, ny));
                        }
                    }
                }

                components.Add(new Component(minX, minY, maxX, maxY, area));
            }
        }

        return components;
    }

    public static void AddForegroundRefinementMask(
        System.Collections.BitArray mask,
        byte[] raster,
        List<Component> components,
        int width,
        int height,
        int stride,
        int minArea,
        int radius)
    {
        foreach (var component in components)
        {
            if (component.Area < minArea)
                continue;

            for (var y = component.MinY; y <= component.MaxY; y++)
            {
                for (var x = component.MinX; x <= component.MaxX; x++)
                {
                    if (!IsForeground(raster, stride, x, y))
                        continue;

                    var yMin = Math.Max(0, y - radius);
                    var yMax = Math.Min(height - 1, y + radius);
                    var xMin = Math.Max(0, x - radius);
                    var xMax = Math.Min(width - 1, x + radius);

                    for (var yy = yMin; yy <= yMax; yy++)
                    {
                        var rowBase = yy * width;
                        for (var xx = xMin; xx <= xMax; xx++)
                        {
                            mask[rowBase + xx] = true;
                        }
                    }
                }
            }
        }
    }

    public static void ApplyMaskedRaster(
        byte[] target, byte[] source, System.Collections.BitArray mask, int width, int height, int stride)
    {
        for (var y = 0; y < height; y++)
        {
            var pixelRowBase = y * width;
            var byteIndex = y * stride;
            var bitOffset = 7;

            for (var x = 0; x < width; x++)
            {
                if (mask[pixelRowBase + x])
                {
                    var bit = (byte)(1 << bitOffset);
                    if ((source[byteIndex] & bit) != 0)
                        target[byteIndex] |= bit;
                    else
                        target[byteIndex] &= (byte)~bit;
                }

                if (bitOffset == 0)
                {
                    bitOffset = 7;
                    byteIndex++;
                }
                else
                {
                    bitOffset--;
                }
            }
        }
    }
}
