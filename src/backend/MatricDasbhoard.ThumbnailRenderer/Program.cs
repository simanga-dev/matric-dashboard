using System.Buffers;
using System.Text.Json;
using PDFtoImage;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace MatricDasbhoard.ThumbnailRenderer;

/// <summary>
/// Processes one untrusted PDF in a short-lived child process of the API, so a parser crash, hang, or memory
/// blow-up cannot affect the API process. Two modes share the same hardening:
/// <list type="bullet">
/// <item><c>MatricDasbhoard.ThumbnailRenderer &lt;input.pdf&gt; &lt;output.webp&gt;</c> renders page one to a
/// bounded WebP thumbnail with PDFium.</item>
/// <item><c>MatricDasbhoard.ThumbnailRenderer --extract-text &lt;input.pdf&gt; &lt;output.json&gt;</c> extracts
/// the text of every page with PdfPig and writes a JSON array of <c>{"page": n, "text": "..."}</c> objects
/// (see <see cref="ExtractTextFlag"/>).</item>
/// </list>
/// <para>
/// The only inputs are the paths, the optional mode flag, and the <see cref="WatchdogEnvironmentVariable"/>
/// deadline; the process opens no network connections and reads no other files or settings.
/// </para>
/// <para>
/// Exit codes (mirrored in the API's <c>PdfChildProcessRunner</c>, for both modes): <see cref="ExitSuccess"/>,
/// <see cref="ExitInvalidPdf"/> for a corrupt, encrypted, empty, or oversized document (permanent), and
/// <see cref="ExitUnexpected"/> for argument, platform, and file access errors (transient). stdout carries only <see cref="StartedMarker"/>;
/// diagnostics go to stderr.
/// </para>
/// </summary>
internal static class Program
{
    /// <summary>The thumbnail or extracted text was written to the output path.</summary>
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
    /// overlap the 128 + signal range. Mirrored in the API's <c>PdfChildProcessRunner</c>.
    /// </summary>
    internal const string StartedMarker = "matric-thumbnail-renderer:started";

    /// <summary>
    /// Environment variable with the watchdog deadline in seconds, set by the API to its own timeout plus a
    /// grace period (mirrored in <c>PdfChildProcessRunner</c>). It is the only input besides the paths and mode flag.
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
    /// First argument that selects text extraction instead of thumbnail rendering. Mirrored in the API's
    /// <c>ProcessPdfTextExtractor</c>.
    /// </summary>
    internal const string ExtractTextFlag = "--extract-text";

    /// <summary>Pages beyond this number are not extracted (past papers have far fewer).</summary>
    private const int MaxTextPages = 1000;

    /// <summary>Characters kept per page; the rest of a pathological page is dropped.</summary>
    private const int MaxPageTextChars = 50_000;

    /// <summary>Characters kept per document, bounding the JSON output the API has to read.</summary>
    private const int MaxDocumentTextChars = 4_000_000;

    /// <summary>
    /// Entry point. Returns one of the documented exit codes and never lets an exception escape.
    /// </summary>
    private static int Main(string[] args)
    {
        StartWatchdog();
        Console.Out.WriteLine(StartedMarker);
        Console.Out.Flush();
        LowerOomPriority();

        var extractText = args.Length == 3 && args[0] == ExtractTextFlag;
        var paths = extractText ? args[1..] : args;
        if (paths.Length != 2 || string.IsNullOrWhiteSpace(paths[0]) || string.IsNullOrWhiteSpace(paths[1]))
        {
            Console.Error.WriteLine("usage: MatricDasbhoard.ThumbnailRenderer [--extract-text] <input.pdf> <output>");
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
            return extractText ? ExtractText(paths[0], paths[1]) : Render(paths[0], paths[1]);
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
        var opened = OpenInput(inputPath, out var pdf);
        if (pdf is null)
        {
            return opened;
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

        return WriteOutput(outputPath, webp);
    }

    /// <summary>
    /// Opens the input PDF after checking that it exists and is within <see cref="MaxInputBytes"/>.
    /// </summary>
    /// <returns>
    /// <see cref="ExitSuccess"/> with an open stream in <paramref name="pdf"/>, or the exit code to return
    /// (with <paramref name="pdf"/> set to <c>null</c>).
    /// </returns>
    private static int OpenInput(string inputPath, out FileStream? pdf)
    {
        pdf = null;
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
            return ExitSuccess;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"input not readable: {ex.GetType().Name}");
            return ExitUnexpected;
        }
    }

    /// <summary>
    /// Writes <paramref name="data"/> to <paramref name="outputPath"/>, which must not already exist.
    /// </summary>
    private static int WriteOutput(string outputPath, ReadOnlySpan<byte> data)
    {
        try
        {
            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"output not writable: {ex.GetType().Name}");
            return ExitUnexpected;
        }

        return ExitSuccess;
    }

    /// <summary>
    /// Extracts the text of every page (in content order) with PdfPig and writes it as a JSON array of
    /// <c>{"page": n, "text": "..."}</c> objects to <paramref name="outputPath"/>. Text is not normalised here;
    /// the API does that. Output is bounded by <see cref="MaxTextPages"/>, <see cref="MaxPageTextChars"/>, and
    /// <see cref="MaxDocumentTextChars"/>; content past those limits is dropped, not reported as an error.
    /// <para>
    /// Exit code policy matches <see cref="Render"/>: once the input is open, a document that cannot be parsed
    /// (corrupt, encrypted, no pages, managed out-of-memory under the heap cap) is <see cref="ExitInvalidPdf"/>.
    /// A single page that fails to extract is written with empty text so one broken page does not lose the
    /// rest of the document.
    /// </para>
    /// </summary>
    private static int ExtractText(string inputPath, string outputPath)
    {
        var opened = OpenInput(inputPath, out var pdf);
        if (pdf is null)
        {
            return opened;
        }

        var json = new ArrayBufferWriter<byte>();
        try
        {
            using (pdf)
            using (var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true }))
            {
                if (document.NumberOfPages <= 0)
                {
                    Console.Error.WriteLine("document has no pages");
                    return ExitInvalidPdf;
                }

                WritePages(document, json);
            }
        }
        catch (Exception ex)
        {
            // Everything here is driven by the document's content, so retrying cannot help.
            Console.Error.WriteLine($"text extraction failed: {ex.GetType().Name}");
            return ExitInvalidPdf;
        }

        return WriteOutput(outputPath, json.WrittenSpan);
    }

    /// <summary>
    /// Serialises the pages of <paramref name="document"/> as a JSON array into <paramref name="output"/>.
    /// </summary>
    private static void WritePages(PdfDocument document, IBufferWriter<byte> output)
    {
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartArray();
        var remaining = MaxDocumentTextChars;
        var pageCount = Math.Min(document.NumberOfPages, MaxTextPages);
        for (var number = 1; number <= pageCount; number++)
        {
            string text;
            try
            {
                text = ContentOrderTextExtractor.GetText(document.GetPage(number));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.Error.WriteLine($"page {number} text extraction failed: {ex.GetType().Name}");
                text = string.Empty;
            }

            text = Truncate(text, Math.Min(MaxPageTextChars, remaining));
            remaining -= text.Length;

            writer.WriteStartObject();
            writer.WriteNumber("page", number);
            writer.WriteString("text", text);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Shortens <paramref name="text"/> to at most <paramref name="maxChars"/> characters without splitting a
    /// surrogate pair, which the JSON writer would reject.
    /// </summary>
    private static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var length = Math.Max(0, maxChars);
        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return text[..length];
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
