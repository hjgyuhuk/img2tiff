using SkiaSharp;
using img2tiff.Helpers;

namespace img2tiff.Binarization;

public class SuBinarization : IBinarizationAlgorithm
{
    private readonly int _windowSize;
    private readonly double _contrastThreshold;
    private readonly double _alpha;

    public SuBinarization(int windowSize = 31, double contrastThreshold = 0.1, double alpha = 0.5)
    {
        _windowSize = windowSize;
        _contrastThreshold = contrastThreshold;
        _alpha = alpha;
    }

    public byte[] Binarize(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;

        var gray = BinarizationHelper.ToGrayscale(source);

        var halfWindow = _windowSize / 2;

        var localMax = new byte[width * height];
        var localMin = new byte[width * height];

        for (var y = 0; y < height; y++)
        {
            var yMin = Math.Max(0, y - halfWindow);
            var yMax = Math.Min(height - 1, y + halfWindow);

            for (var x = 0; x < width; x++)
            {
                var xMin = Math.Max(0, x - halfWindow);
                var xMax = Math.Min(width - 1, x + halfWindow);

                byte maxVal = 0;
                byte minVal = 255;

                for (var yy = yMin; yy <= yMax; yy++)
                {
                    var rowBase = yy * width;
                    for (var xx = xMin; xx <= xMax; xx++)
                    {
                        var val = gray[rowBase + xx];
                        if (val > maxVal) maxVal = val;
                        if (val < minVal) minVal = val;
                    }
                }

                var pos = y * width + x;
                localMax[pos] = maxVal;
                localMin[pos] = minVal;
            }
        }

        var raster = new byte[stride * height];

        for (var y = 0; y < height; y++)
        {
            var pixelRowBase = y * width;
            var byteIndex = y * stride;
            var bitOffset = 7;

            for (var x = 0; x < width; x++)
            {
                var pos = pixelRowBase + x;
                var maxVal = localMax[pos];
                var minVal = localMin[pos];

                var epsilon = 1e-6;
                var contrast = (double)(maxVal - minVal) / (maxVal + minVal + epsilon);

                double threshold;
                if (contrast > _contrastThreshold)
                {
                    threshold = minVal + _alpha * (maxVal - minVal);
                }
                else
                {
                    threshold = (maxVal + minVal) / 2.0;
                }

                if (gray[pos] < threshold)
                    raster[byteIndex] |= (byte)(1 << bitOffset);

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
