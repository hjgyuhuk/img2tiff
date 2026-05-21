using System.ComponentModel;
using BitMiracle.LibTiff.Classic;
using SkiaSharp;
using Spectre.Console;
using Spectre.Console.Cli;

var app = new CommandApp<ConvertCommand>();
app.Configure(config => { config.SetApplicationName("img2tiff"); });

await app.RunAsync(args);

internal class ConvertCommand : AsyncCommand<ConvertCommand.Settings>
{
    public class Settings : CommandSettings
    {
        [CommandArgument(0, "[files]")]
        [Description("Input image files (PNG or JPG, supports glob like *.jpg)")]
        public string[] Files { get; init; } = [];

        [CommandOption("-o|--output")]
        [Description(
            "Output TIFF file path. If specified, all inputs merge into one multi-page TIFF. Otherwise, one TIFF per input.")]
        public string? Output { get; init; }

        [CommandOption("-m|--method")]
        [Description("Binarization method: global, sauvola, niblack, or hybrid (default: hybrid)")]
        [DefaultValue("hybrid")]
        public string Method { get; init; } = "hybrid";

        [CommandOption("-t|--threshold")]
        [Description("Global threshold (0-255, default: 128, only used with global method)")]
        [DefaultValue(128)]
        public int Threshold { get; init; } = 128;
    }

    protected override async Task<int> ExecuteAsync(CommandContext context, Settings settings,
        CancellationToken cancellationToken)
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

        if (settings.Method is not ("global" or "sauvola" or "niblack" or "hybrid"))
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Invalid method. Use 'global', 'sauvola', 'niblack' or 'hybrid'.[/]");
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
            "hybrid" => HybridSauvolaNiblackBinarize(source),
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

        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray = ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

        const int windowSize = 25;
        const double k = 0.2;
        const double r = 128.0;
        var halfWindow = windowSize / 2;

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

        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;
        var raster = new byte[stride * height];

        var gray = ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

        const int windowSize = 25;
        const double k = -0.2;
        var halfWindow = windowSize / 2;

        for (var y = 0; y < height; y++)
        {
            var yMin = Math.Max(0, y - halfWindow);
            var yMax = Math.Min(height - 1, y + halfWindow);

            // 行级不变量：提到外层循环
            var rowByteBase = y * stride;
            var pixelRowBase = y * width;
            var yCount = yMax - yMin + 1;

            // 用计数器替代内层循环中的除法与取模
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

    private static byte[] HybridSauvolaNiblackBinarize(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var width = source.Width;
        var height = source.Height;
        var stride = (width + 7) / 8;

        var gray = ToGrayscale(source);
        var integral = new IntegralImage(gray, width, height);

        // 1) 全局 Sauvola 初稿
        var raster = SauvolaPass(gray, integral, width, height, stride);

        // 2) 连通域分析
        var components = FindForegroundComponents(raster, width, height, stride);

        // 3) 过滤噪点 + 建立前景附近的像素级精修掩码
        const int minComponentArea = 20;
        const int refinementRadius = 2;
        var refinementMask = BuildForegroundRefinementMask(
            raster, components,
            width, height, stride,
            minComponentArea, refinementRadius);

        // 4) 只在掩码内用 Niblack 精修，掩码外保留 Sauvola 结果
        const int niblackWindowSize = 25;
        const double niblackK = -0.2;
        var halfWindow = niblackWindowSize / 2;

        NiblackMaskedPass(
            raster, gray, integral, refinementMask,
            width, height, stride,
            halfWindow, niblackK);

        return raster;
    }

    private static System.Collections.BitArray BuildForegroundRefinementMask(
        byte[] raster,
        List<Component> components,
        int width,
        int height,
        int stride,
        int minArea,
        int radius)
    {
        var mask = new System.Collections.BitArray(width * height);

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

        return mask;
    }

    private static void NiblackMaskedPass(
        byte[] raster, byte[] gray, IntegralImage integral, System.Collections.BitArray refinementMask,
        int width, int height, int stride,
        int halfWindow, double k)
    {
        for (var y = 0; y < height; y++)
        {
            var wyMin = Math.Max(0, y - halfWindow);
            var wyMax = Math.Min(height - 1, y + halfWindow);
            var yCount = wyMax - wyMin + 1;

            var pixelRowBase = y * width;
            var byteIndex = y * stride;
            var bitOffset = 7;

            for (var x = 0; x < width; x++)
            {
                if (refinementMask[pixelRowBase + x])
                {
                    var wxMin = Math.Max(0, x - halfWindow);
                    var wxMax = Math.Min(width - 1, x + halfWindow);

                    var count = (wxMax - wxMin + 1) * yCount;
                    var sum = integral.Sum(wxMin, wyMin, wxMax, wyMax);
                    var sumSq = integral.SumSq(wxMin, wyMin, wxMax, wyMax);

                    var mean = sum / (double)count;
                    var variance = (sumSq / (double)count) - (mean * mean);
                    var std = Math.Sqrt(Math.Max(0, variance));
                    var threshold = mean + k * std;

                    var bit = (byte)(1 << bitOffset);
                    if (gray[pixelRowBase + x] < threshold)
                        raster[byteIndex] |= bit;
                    else
                        raster[byteIndex] &= (byte)~bit;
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

    private static byte[] SauvolaPass(
        byte[] gray, IntegralImage integral, int width, int height, int stride)
    {
        var raster = new byte[stride * height];

        const int windowSize = 25;
        const double k = 0.2;
        const double r = 128.0;
        var halfWindow = windowSize / 2;

        for (var y = 0; y < height; y++)
        {
            var yMin = Math.Max(0, y - halfWindow);
            var yMax = Math.Min(height - 1, y + halfWindow);
            var yCount = yMax - yMin + 1;

            var pixelRowBase = y * width;
            var byteIndex = y * stride;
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
                var threshold = mean * (1.0 + k * ((std / r) - 1.0));

                if (gray[pixelRowBase + x] < threshold)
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

    private readonly record struct Component(int MinX, int MinY, int MaxX, int MaxY, int Area);

    private static List<Component> FindForegroundComponents(
        byte[] raster, int width, int height, int stride)
    {
        // BitArray 比 bool[] 节省 8 倍内存，对大图 cache 更友好
        var visited = new System.Collections.BitArray(width * height);
        var components = new List<Component>();

        // 复用同一个 Queue，避免每个连通域重新分配
        // 存 (x, y) 消除出队时的除法和取模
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

                    // 8-连通（含对角线），适合处理斜体及汉字笔画
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            // (dx | dy) == 0 仅当 dx=0 且 dy=0，跳过自身
                            if ((dx | dy) == 0) continue;

                            var nx = cx + dx;
                            var ny = cy + dy;

                            // 无符号比较：同时处理 < 0 和 >= size，省一次判断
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

                // BFS 必须完整运行以正确标记 visited；面积过滤由 hybrid 调用方处理。
                components.Add(new Component(minX, minY, maxX, maxY, area));
            }
        }

        return components;
    }

    private static bool IsForeground(byte[] raster, int stride, int x, int y)
    {
        return (raster[y * stride + (x >> 3)] & (1 << (7 - (x & 7)))) != 0;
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
