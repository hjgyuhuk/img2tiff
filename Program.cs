using System.ComponentModel;
using BitMiracle.LibTiff.Classic;
using SkiaSharp;
using Spectre.Console;
using Spectre.Console.Cli;
using img2tiff.Binarization;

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
        [Description("Binarization method: global, sauvola, niblack, wolf, or su (default: wolf)")]
        [DefaultValue("wolf")]
        public string Method { get; init; } = "wolf";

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

        if (settings.Method is not ("global" or "sauvola" or "niblack" or "wolf" or "su"))
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Invalid method. Use 'global', 'sauvola', 'niblack', 'wolf' or 'su'.[/]");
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
        IBinarizationAlgorithm algorithm = settings.Method switch
        {
            "niblack" => new NiblackBinarization(),
            "sauvola" => new SauvolaBinarization(),
            "wolf" => new WolfJolionBinarization(),
            "su" => new SuBinarization(),
            _ => new GlobalBinarization((byte)settings.Threshold),
        };

        return algorithm.Binarize(source);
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
