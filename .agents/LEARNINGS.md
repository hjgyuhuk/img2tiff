# Tech Learnings

## .NET Image Processing (SkiaSharp & Integral Image)
Adaptive thresholding algorithms like Sauvola and Niblack calculate local statistics (mean, variance) in a sliding window around each pixel. Doing this naively is extremely slow on high-resolution images.

### ✅ Best Practices
- **Use Integral Images for Rolling Window Statistics**: Computing cumulative sums (`Sum`) and cumulative squared sums (`SumSq`) reduces arbitrary-sized window statistical operations to a constant $O(1)$ operations per pixel. This scales perfectly to ultra-high-resolution scans.
- **Explicit Disposal of Native Resources**: `SKBitmap` wraps native Skia objects. Always use `using` statements or call `.Dispose()` explicitly to avoid leaking unmanaged graphics memory.

### ⚠️ Gotchas & Solutions
| Symptom | Root Cause | Solution |
| :--- | :--- | :--- |
| Extreme slowdown on larger thresholding windows (e.g., 51x51) | Naive sliding window calculation of mean and variance has $O(W^2)$ complexity per pixel | Implement an `IntegralImage` lookup table to calculate local sum and sum of squares in $O(1)$ complexity |
| Out of memory or native crashes in long-running CLI sessions | `SKBitmap` objects are not garbage collected instantly due to relying on unmanaged memory | Wrap `SKBitmap` creation in `using` blocks to force immediate resource release |

### 📋 Reusable Patterns
```csharp
internal class IntegralImage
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

                _integral[iiRowOffset + x + 1] = val + _integral[iiRowOffset + x] + _integral[iiPrevRowOffset + x + 1] - _integral[iiPrevRowOffset + x];
                _integralSq[iiRowOffset + x + 1] = valSq + _integralSq[iiRowOffset + x] + _integralSq[iiPrevRowOffset + x + 1] - _integralSq[iiPrevRowOffset + x];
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
```

### 🔗 References
- Sauvola, J. & Pietikäinen, M. (2000). *Adaptive document image binarization*. Pattern Recognition, 33(2), 225-236.

---

## TIFF Generation with LibTiff.NET
LibTiff.NET allows low-level field tagging and raw encoding for standard-compliant TIFF documents.

### ✅ Best Practices
- **Standardize CCITT FAX4 for 1-bit Document Images**: When encoding black-and-white scanned texts, setting compression to `CCITTFAX4` and photometric to `MINISWHITE` guarantees maximum compression compatibility with archive viewers and PDF converters.
- **Set X/Y Resolution and Resolution Unit**: Many document pipelines and OCR engines (like Tesseract) expect explicit dpi resolutions (typically 300f). Always set `TiffTag.XRESOLUTION`, `TiffTag.YRESOLUTION`, and `TiffTag.RESOLUTIONUNIT` to ensure compatibility.

### ⚠️ Gotchas & Solutions
| Symptom | Root Cause | Solution |
| :--- | :--- | :--- |
| Subsequent pages overwriting the first page in multi-page exports | Failure to commit directory state before transitioning to the next page | Call `tiff.WriteDirectory()` before beginning to write fields and pixels for all pages starting with index 1 (the second page) |

### 📋 Reusable Patterns
```csharp
private static void WriteMultiPageTiffG4(string path, List<(byte[] raster, int width, int height)> pages)
{
    using var tiff = Tiff.Open(path, "w");
    if (tiff == null) throw new Exception("Failed to open TIFF file for writing.");

    for (var i = 0; i < pages.Count; i++)
    {
        var (raster, width, height) = pages[i];

        // Prepare directory for subsequent pages
        if (i > 0)
        {
            tiff.WriteDirectory();
        }

        // Set crucial TIFF fields for CCITT G4 Black and White encoding
        tiff.SetField(TiffTag.IMAGEWIDTH, width);
        tiff.SetField(TiffTag.IMAGELENGTH, height);
        tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTFAX4);
        tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
        tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
        tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
        tiff.SetField(TiffTag.FILLORDER, FillOrder.MSB2LSB);
        tiff.SetField(TiffTag.XRESOLUTION, 300f);
        tiff.SetField(TiffTag.YRESOLUTION, 300f);
        tiff.SetField(TiffTag.RESOLUTIONUNIT, (int)ResUnit.INCH);

        tiff.WriteEncodedStrip(0, raster, raster.Length);
    }

    tiff.Close();
}
```

### 🔗 References
- [BitMiracle LibTiff.NET Documentation](https://bitmiracle.github.io/libtiff.net/)
