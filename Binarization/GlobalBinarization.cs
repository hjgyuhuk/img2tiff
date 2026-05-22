using SkiaSharp;
using img2tiff.Helpers;

namespace img2tiff.Binarization;

public class GlobalBinarization : IBinarizationAlgorithm
{
    private readonly byte _threshold;

    public GlobalBinarization(byte threshold = 128)
    {
        _threshold = threshold;
    }

    public byte[] Binarize(SKBitmap source)
    {
        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray = BinarizationHelper.ToGrayscale(source);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pixelIndex = y * width + x;
                var bitIndex = y * stride * 8 + x;
                var byteIndex = bitIndex / 8;
                var bitOffset = 7 - (bitIndex % 8);

                if (gray[pixelIndex] < _threshold)
                {
                    raster[byteIndex] |= (byte)(1 << bitOffset);
                }
            }
        }

        return raster;
    }
}
