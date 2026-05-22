using SkiaSharp;
using img2tiff.Helpers;

namespace img2tiff.Binarization;

public class SauvolaBinarization : IBinarizationAlgorithm
{
    private readonly int _windowSize;
    private readonly double _k;
    private readonly double _r;

    public SauvolaBinarization(int windowSize = 25, double k = 0.2, double r = 128.0)
    {
        _windowSize = windowSize;
        _k = k;
        _r = r;
    }

    public byte[] Binarize(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray = BinarizationHelper.ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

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
                var threshold = mean * (1.0 + _k * ((std / _r) - 1.0));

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
