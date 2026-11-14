using PDFtoImage;
using SkiaSharp;

namespace MatricDasbhoard.ThumbnailRenderer;

/// <summary>
/// Renders page one of a PDF to a bounded WebP thumbnail. Runs as a short-lived child process of the API so a
/// PDFium crash, hang, or memory blow-up cannot affect the API process.
/// <para>
/// Usage: <c>MatricDasbhoard.ThumbnailRenderer &lt;input.pdf&gt; &lt;output.webp&gt;</c>. The only inputs are
/// the two paths and the <see cref="WatchdogEnvironmentVariable"/> deadline; the process opens no network
/// connections and reads no other files or settings.
/// </para>
/// <para>
/// Exit codes (mirrored in the API's <c>ProcessPdfThumbnailRenderer</c>): <see cref="ExitSuccess"/>,
/// <see cref="ExitInvalidPdf"/> for a corrupt, encrypted, empty, or oversized document (permanent), and
/// <see cref="ExitUnexpected"/> for argument, platform, and file access errors (transient). stdout carries only <see cref="StartedMarker"/>;
/// diagnostics go to stderr.
/// </para>
/// </summary>
internal static class Program
{
    /// <summary>The thumbnail was written to the output path.</summary>
    internal const int ExitSuccess = 0;

    /// <summary>
    /// The document is corrupt, encrypted, has no pages, exceeds the size limit, or failed while rendering or
    /// encoding (including managed out-of-memory).
    /// </summary>
    internal const int ExitInvalidPdf = 2;

    /// <summary>Wrong arguments, unsupported platform, or the input or output file could not be accessed.</summary>
    internal const int ExitUnexpected = 3;

    /// <summary>
    /// Printed to stdout as soon as managed code runs. It lets the API tell a crash during rendering (marker
    /// present, then a signal) from a .NET host or deployment failure (no marker), whose truncated exit codes
    /// overlap the 128 + signal range. Mirrored in the API's <c>ProcessPdfThumbnailRenderer</c>.
    /// </summary>
    internal const string StartedMarker = "matric-thumbnail-renderer:started";

    /// <summary>
    /// Environment variable with the watchdog deadline in seconds, set by the API to its own timeout plus a
    /// grace period (mirrored in <c>ProcessPdfThumbnailRenderer</c>). It is the only input besides the two paths.
    /// </summary>
    internal const string WatchdogEnvironmentVariable = "MATRIC_THUMBNAIL_WATCHDOG_SECONDS";

    /// <summary>Watchdog deadline when the variable is missing or invalid: the API's maximum timeout plus grace.</summary>
    private const int DefaultWatchdogSeconds = 305;

    /// <summary>Upper bound for the watchdog deadline, whatever the environment says.</summary>
    private const int MaxWatchdogSeconds = 3600;

    /// <summary>The maximum length, in pixels, of the thumbnail's longest side.</summary>
    private const int MaxDimension = 480;

    /// <summary>WebP encoder quality (0-100).</summary>
    private const int WebPQuality = 80;

    /// <summary>Matches the past paper upload limit; larger inputs are rejected without being parsed.</summary>
    private const long MaxInputBytes = 50L * 1024 * 1024;

    /// <summary>
    /// Entry point. Returns one of the documented exit codes and never lets an exception escape.
    /// </summary>
    private static int Main(string[] args)
    {
        StartWatchdog();
        Console.Out.WriteLine(StartedMarker);
        Console.Out.Flush();
        LowerOomPriority();

        if (args.Length != 2 || string.IsNullOrWhiteSpace(args[0]) || string.IsNullOrWhiteSpace(args[1]))
        {
            Console.Error.WriteLine("usage: MatricDasbhoard.ThumbnailRenderer <input.pdf> <output.webp>");
            return ExitUnexpected;
        }

        // PDFtoImage ships native PDFium only for these platforms.
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine("unsupported platform");
            return ExitUnexpected;
        }

        try
        {
            return Render(args[0], args[1]);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"unexpected error: {ex.GetType().Name}: {ex.Message}");
            return ExitUnexpected;
        }
    }

    /// <summary>
    /// Starts a dedicated background thread that terminates the process with <see cref="Environment.FailFast(string)"/>
    /// once the deadline passes, so the renderer can never outlive the API's timeout (for example when the API
    /// process dies before it can kill this one). A dedicated thread keeps working even if the thread pool or
    /// the main thread is stuck in native code.
    /// </summary>
    private static void StartWatchdog()
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable(WatchdogEnvironmentVariable),
            System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            && parsed is > 0 and <= MaxWatchdogSeconds
                ? parsed
                : DefaultWatchdogSeconds;

        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            Environment.FailFast("thumbnail renderer watchdog deadline exceeded");
        })
        {
            IsBackground = true,
            Name = "renderer-watchdog"
        };
        watchdog.Start();
    }

    /// <summary>
    /// Asks the Linux OOM killer to pick this process first, so memory pressure from a hostile PDF never
    /// costs the API process. Best effort: failures (non-Linux, restricted /proc) are ignored.
    /// </summary>
    private static void LowerOomPriority()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            File.WriteAllText("/proc/self/oom_score_adj", "1000");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not fatal: the process still runs with the default OOM score.
        }
    }

    /// <summary>
    /// Loads the document once, renders page one to fit within <see cref="MaxDimension"/>, flattens it onto
    /// white, and writes the WebP to <paramref name="outputPath"/> (which must not already exist).
    /// <para>
    /// Exit code policy: problems with the arguments or with opening the input or writing the output are
    /// environmental (<see cref="ExitUnexpected"/>, retried). Once the input is open, any exception while
    /// rendering or encoding (PDFium errors, managed <see cref="OutOfMemoryException"/> under the heap cap,
    /// Skia or WebP failures) is caused by the document and is <see cref="ExitInvalidPdf"/> (permanent).
    /// </para>
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static int Render(string inputPath, string outputPath)
    {
        FileStream pdf;
        try
        {
            var input = new FileInfo(inputPath);
            if (!input.Exists)
            {
                Console.Error.WriteLine("input file not found");
                return ExitUnexpected;
            }

            if (input.Length > MaxInputBytes)
            {
                Console.Error.WriteLine($"input exceeds {MaxInputBytes} bytes");
                return ExitInvalidPdf;
            }

            pdf = input.OpenRead();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"input not readable: {ex.GetType().Name}");
            return ExitUnexpected;
        }

        byte[] webp;
        try
        {
            using (pdf)
            {
                // One document load: fix the height and let PDFtoImage derive the width from the aspect ratio.
                // Portrait pages come out within bounds; wider pages are scaled down in EncodeWebP. (Passing
                // both Width and Height stretches the page instead of fitting it.) A pathologically wide page
                // can exhaust native memory; the OOM killer then ends this process by signal, which the API
                // reports as a permanent failure.
                using var rendered = Conversion.ToImage(pdf, page: 0, leaveOpen: false, options: new RenderOptions(
                    Height: MaxDimension, WithAspectRatio: true,
                    WithAnnotations: true, BackgroundColor: SKColors.White));
                webp = EncodeWebP(rendered);
            }

            if (webp.Length == 0)
            {
                Console.Error.WriteLine("webp encoding produced no data");
                return ExitInvalidPdf;
            }
        }
        catch (Exception ex)
        {
            // Everything here is driven by the document's content, so retrying cannot help.
            Console.Error.WriteLine($"render failed: {ex.GetType().Name}");
            return ExitInvalidPdf;
        }

        try
        {
            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(webp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"output not writable: {ex.GetType().Name}");
            return ExitUnexpected;
        }

        return ExitSuccess;
    }

    /// <summary>
    /// Scales a size so its longest side is at most <paramref name="maxDimension"/>, keeping the aspect ratio.
    /// Sizes already within the bound are returned unchanged; degenerate sizes fall back to a square.
    /// </summary>
    private static (int Width, int Height) FitWithin(int width, int height, int maxDimension)
    {
        if (width <= 0 || height <= 0)
        {
            return (maxDimension, maxDimension);
        }

        if (width <= maxDimension && height <= maxDimension)
        {
            return (width, height);
        }

        var scale = (double)maxDimension / Math.Max(width, height);
        return (Math.Clamp((int)Math.Round(width * scale), 1, maxDimension),
            Math.Clamp((int)Math.Round(height * scale), 1, maxDimension));
    }

    /// <summary>
    /// Draws the bitmap onto an opaque white surface (downscaling if PDFium exceeded the bound) and encodes
    /// it as WebP, so thumbnails never carry transparency.
    /// </summary>
    private static byte[] EncodeWebP(SKBitmap bitmap)
    {
        var (width, height) = FitWithin(bitmap.Width, bitmap.Height, MaxDimension);

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        using var source = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(source, new SKRect(0, 0, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Webp, WebPQuality);
        return data?.ToArray() ?? [];
    }
}
