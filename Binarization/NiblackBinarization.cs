using SkiaSharp;
using img2tiff.Helpers;

namespace img2tiff.Binarization;

public class NiblackBinarization : IBinarizationAlgorithm
{
    private readonly int _windowSize;
    private readonly double _k;

    public NiblackBinarization(int windowSize = 25, double k = -0.2)
    {
        _windowSize = windowSize;
        _k = k;
    }

    public byte[] Binarize(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;

        var gray = BinarizationHelper.ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

        return NiblackPass(gray, integral, width, height, stride);
    }

    private byte[] NiblackPass(
        byte[] gray, IntegralImage integral, int width, int height, int stride)
    {
        var raster = new byte[stride * height];

        var halfWindow = _windowSize / 2;

        for (var y = 0; y < height; y++)
        {
            var yMin = Math.Max(0, y - halfWindow);
            var yMax = Math.Min(height - 1, y + halfWindow);

            var rowByteBase = y * stride;
            var pixelRowBase = y * width;
            var yCount = yMax - yMin + 1;

            var byteIndex = rowByteBase;
            var bitOffset = 7;

            for (var x = 0; x < width; x++)
            {
                var xMin = Math.Max(0, x - halfWindow);
                var xMax = Math.Min(width - 1, x + halfWindow);

                var count = (xMax - xMin + 1) * yCount;
                var sum = integral.Sum(xMin, yMin, xMax, yMax);
                var sumSq = integral.SumSq(xMin, yMin, xMax, yMax);

                var mean = sum / (double)count;
                var variance = (sumSq / (double)count) - (mean * mean);
                var std = Math.Sqrt(Math.Max(0, variance));
                var threshold = mean + _k * std;

                if (gray[pixelRowBase + x] < threshold)
                {
                    raster[byteIndex] |= (byte)(1 << bitOffset);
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

        return raster;
    }
}
