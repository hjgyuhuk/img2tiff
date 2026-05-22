using SkiaSharp;

namespace img2tiff.Binarization;

public interface IBinarizationAlgorithm
{
    byte[] Binarize(SKBitmap source);
}
