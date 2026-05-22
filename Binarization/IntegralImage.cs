namespace img2tiff.Binarization;

public class IntegralImage
{
    private readonly double[] _integral;
    private readonly double[] _integralSq;
    private readonly int _width;

    public IntegralImage(byte[] data, int width, int height)
    {
        _width = width;
        var w = width + 1;
        _integral = new double[w * (height + 1)];
        _integralSq = new double[w * (height + 1)];

        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * width;
            var iiRowOffset = (y + 1) * w;
            var iiPrevRowOffset = y * w;

            for (var x = 0; x < width; x++)
            {
                var val = data[rowOffset + x];
                var valSq = val * val;

                _integral[iiRowOffset + x + 1] = val + _integral[iiRowOffset + x] + _integral[iiPrevRowOffset + x + 1] -
                                                 _integral[iiPrevRowOffset + x];
                _integralSq[iiRowOffset + x + 1] = valSq + _integralSq[iiRowOffset + x] +
                    _integralSq[iiPrevRowOffset + x + 1] - _integralSq[iiPrevRowOffset + x];
            }
        }
    }

    public double Sum(int x1, int y1, int x2, int y2)
    {
        var w = _width + 1;
        return _integral[(y2 + 1) * w + (x2 + 1)]
               - _integral[(y2 + 1) * w + x1]
               - _integral[y1 * w + (x2 + 1)]
               + _integral[y1 * w + x1];
    }

    public double SumSq(int x1, int y1, int x2, int y2)
    {
        var w = _width + 1;
        return _integralSq[(y2 + 1) * w + (x2 + 1)]
               - _integralSq[(y2 + 1) * w + x1]
               - _integralSq[y1 * w + (x2 + 1)]
               + _integralSq[y1 * w + x1];
    }
}
