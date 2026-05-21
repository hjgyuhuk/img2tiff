using System.ComponentModel;
using BitMiracle.LibTiff.Classic;
using SkiaSharp;
using Spectre.Console;
using Spectre.Console.Cli;

var app = new CommandApp<ConvertCommand>();
app.Configure(config =>
{
    config.SetApplicationName("img2tiff");
});

await app.RunAsync(args);

internal class ConvertCommand : AsyncCommand<ConvertCommand.Settings>
{
    public class Settings : CommandSettings
    {
        [CommandArgument(0, "[files]")]
        [Description("Input image files (PNG or JPG, supports glob like *.jpg)")]
        public string[] Files { get; init; } = [];

        [CommandOption("-o|--output")]
        [Description("Output TIFF file path. If specified, all inputs merge into one multi-page TIFF. Otherwise, one TIFF per input.")]
        public string? Output { get; init; }

        [CommandOption("-m|--method")]
        [Description("Binarization method: global, sauvola, or niblack (default: niblack)")]
        [DefaultValue("niblack")]
        public string Method { get; init; } = "niblack";

        [CommandOption("-t|--threshold")]
        [Description("Global threshold (0-255, default: 128, only used with global method)")]
        [DefaultValue(128)]
        public int Threshold { get; init; } = 128;
    }

    protected override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Files.Length == 0)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] No input files specified.[/]");
            return 1;
        }

        var validInputs = new List<string>();
        foreach (var input in settings.Files)
        {
            var ext = Path.GetExtension(input).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg"))
            {
                AnsiConsole.MarkupLine($"[yellow]Warning:[/] Skipping unsupported file: [yellow]{input}[/]");
                continue;
            }

            if (!File.Exists(input))
            {
                AnsiConsole.MarkupLine($"[yellow]Warning:[/] File not found: [yellow]{input}[/]");
                continue;
            }

            validInputs.Add(input);
        }

        if (validInputs.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] No valid input files.[/]");
            return 1;
        }

        if (settings.Method is not ("global" or "sauvola" or "niblack"))
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Invalid method. Use 'global', 'sauvola', or 'niblack'.[/]");
            return 1;
        }

        AnsiConsole.MarkupLine($"[bold]Files:[/] {validInputs.Count}");
        AnsiConsole.MarkupLine($"[bold]Method:[/] {settings.Method}");
        if (settings.Method == "global")
        {
            AnsiConsole.MarkupLine($"[bold]Threshold:[/] {settings.Threshold}");
        }
        AnsiConsole.WriteLine();

        try
        {
            if (settings.Output != null)
            {
                await ConvertToMultiPage(validInputs, settings);
            }
            else
            {
                await ConvertOneToOne(validInputs, settings);
            }

            AnsiConsole.MarkupLine($"\n[green]Success:[/] All files converted to TIFF G4");
            return 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {ex.Message}");
            return 1;
        }
    }

    private async Task ConvertOneToOne(List<string> inputs, Settings settings)
    {
        var progress = AnsiConsole.Progress();
        progress.AutoClear(true);
        progress.Columns(new ProgressColumn[]
        {
            new TaskDescriptionColumn(),
            new ProgressBarColumn(),
            new PercentageColumn(),
            new RemainingTimeColumn(),
        });

        await progress.StartAsync(async ctx =>
        {
            var task = ctx.AddTask("Converting");
            task.MaxValue = inputs.Count;

            foreach (var input in inputs)
            {
                task.Description = Path.GetFileName(input);

                var output = Path.ChangeExtension(input, ".tiff");
                await using var inputStream = File.OpenRead(input);
                using var original = SKBitmap.Decode(inputStream);

                if (original != null)
                {
                    var raster = Binarize(original, settings);
                    WriteTiffG4(output, raster, original.Width, original.Height);
                    original.Dispose();
                }

                task.Increment(1);
            }
        });
    }

    private async Task ConvertToMultiPage(List<string> inputs, Settings settings)
    {
        var pages = new List<(byte[] raster, int width, int height)>();

        var progress = AnsiConsole.Progress();
        progress.AutoClear(true);
        progress.Columns(new ProgressColumn[]
        {
            new TaskDescriptionColumn(),
            new ProgressBarColumn(),
            new PercentageColumn(),
            new RemainingTimeColumn(),
        });

        await progress.StartAsync(async ctx =>
        {
            var task = ctx.AddTask("Reading images");
            task.MaxValue = inputs.Count;

            foreach (var input in inputs)
            {
                task.Description = Path.GetFileName(input);

                await using var inputStream = File.OpenRead(input);
                using var original = SKBitmap.Decode(inputStream);

                if (original != null)
                {
                    var raster = Binarize(original, settings);
                    pages.Add((raster, original.Width, original.Height));
                    original.Dispose();
                }

                task.Increment(1);
            }
        });

        AnsiConsole.WriteLine();
        WriteMultiPageTiffG4(settings.Output!, pages);
    }

    private static byte[] Binarize(SKBitmap source, Settings settings)
    {
        return settings.Method switch
        {
            "niblack" => NiblackBinarize(source),
            "sauvola" => SauvolaBinarize(source),
            _ => GlobalBinarize(source, (byte)settings.Threshold),
        };
    }

    private static byte[] ToGrayscale(SKBitmap source)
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

    private static byte[] GlobalBinarize(SKBitmap source, byte threshold)
    {
        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray = ToGrayscale(source);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pixelIndex = y * width + x;
                var bitIndex = y * stride * 8 + x;
                var byteIndex = bitIndex / 8;
                var bitOffset = 7 - (bitIndex % 8);

                if (gray[pixelIndex] < threshold)
                {
                    raster[byteIndex] |= (byte)(1 << bitOffset);
                }
            }
        }

        return raster;
    }

    private static byte[] SauvolaBinarize(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var width  = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray     = ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

        const int    windowSize = 25;
        const double k          = 0.2;
        const double r          = 128.0;
        var          halfWindow = windowSize / 2;

        for (var y = 0; y < height; y++)
        {
            var yMin = Math.Max(0, y - halfWindow);
            var yMax = Math.Min(height - 1, y + halfWindow);

            var rowByteBase  = y * stride;
            var pixelRowBase = y * width;
            var yCount       = yMax - yMin + 1;

            var byteIndex = rowByteBase;
            var bitOffset = 7;

            for (var x = 0; x < width; x++)
            {
                var xMin = Math.Max(0, x - halfWindow);
                var xMax = Math.Min(width - 1, x + halfWindow);

                var count = (xMax - xMin + 1) * yCount;
                var sum   = integral.Sum(xMin, yMin, xMax, yMax);
                var sumSq = integral.SumSq(xMin, yMin, xMax, yMax);

                var mean      = sum / (double)count;
                var variance  = (sumSq / (double)count) - (mean * mean);
                var std       = Math.Sqrt(Math.Max(0, variance));
                var threshold = mean * (1.0 + k * ((std / r) - 1.0));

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

    private static byte[] NiblackBinarize(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var width  = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray     = ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

        const int    windowSize = 25;
        const double k          = -0.2;
        var          halfWindow = windowSize / 2;

        for (var y = 0; y < height; y++)
        {
            var yMin = Math.Max(0, y - halfWindow);
            var yMax = Math.Min(height - 1, y + halfWindow);

            // 行级不变量：提到外层循环
            var rowByteBase  = y * stride;
            var pixelRowBase = y * width;
            var yCount       = yMax - yMin + 1;

            // 用计数器替代内层循环中的除法与取模
            var byteIndex = rowByteBase;
            var bitOffset = 7;

            for (var x = 0; x < width; x++)
            {
                var xMin = Math.Max(0, x - halfWindow);
                var xMax = Math.Min(width - 1, x + halfWindow);

                var count = (xMax - xMin + 1) * yCount;
                var sum   = integral.Sum(xMin, yMin, xMax, yMax);
                var sumSq = integral.SumSq(xMin, yMin, xMax, yMax);

                var mean      = sum / (double)count;
                var variance  = (sumSq / (double)count) - (mean * mean);
                var std       = Math.Sqrt(Math.Max(0, variance));
                var threshold = mean + k * std;

                if (gray[pixelRowBase + x] < threshold)
                {
                    raster[byteIndex] |= (byte)(1 << bitOffset);
                }

                // 更新位游标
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

    private static void WriteTiffG4(string path, byte[] raster, int width, int height)
    {
        using var tiff = Tiff.Open(path, "w");
        if (tiff == null) throw new Exception("Failed to open TIFF file for writing.");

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
        tiff.Close();
    }

    private static void WriteMultiPageTiffG4(string path, List<(byte[] raster, int width, int height)> pages)
    {
        using var tiff = Tiff.Open(path, "w");
        if (tiff == null) throw new Exception("Failed to open TIFF file for writing.");

        for (var i = 0; i < pages.Count; i++)
        {
            var (raster, width, height) = pages[i];

            if (i > 0)
            {
                tiff.WriteDirectory();
            }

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
}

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
