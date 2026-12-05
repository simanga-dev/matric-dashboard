using System.Text.Json;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Extracts PDF text in the isolated <c>MatricDasbhoard.ThumbnailRenderer</c> child process (its
/// <c>--extract-text</c> mode, backed by PdfPig), so a parser crash, hang, or memory blow-up never affects the
/// API process. Process isolation, the one-at-a-time gate shared with thumbnail rendering, temp file handling,
/// and the exit code mapping live in <see cref="PdfChildProcessRunner"/>; this class reads and validates the
/// JSON page array the child writes. Permanent failures carry
/// <see cref="ErrorMessages.PastPapers.TextExtractionFailed"/>; transient ones carry
/// <see cref="ErrorMessages.PastPapers.TextExtractionUnavailable"/>.
/// </summary>
internal sealed class ProcessPdfTextExtractor : IPdfTextExtractor
{
    /// <summary>The child's text extraction mode flag (mirrors the renderer's <c>Program.ExtractTextFlag</c>).</summary>
    internal const string ExtractTextFlag = "--extract-text";

    /// <summary>
    /// The largest JSON output accepted from the child. The child caps extracted text at four million
    /// characters, which stays well below this even with JSON escaping.
    /// </summary>
    internal const long MaxOutputBytes = 32L * 1024 * 1024;

    /// <summary>The most pages accepted from the child (mirrors the child's own page cap).</summary>
    internal const int MaxPages = 1000;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly PdfChildProcessRunner _runner;
    private readonly ILogger<ProcessPdfTextExtractor> _logger;
    private readonly PdfChildProcessJob<IReadOnlyList<PdfPageText>> _job;

    /// <summary>
    /// Creates the extractor.
    /// </summary>
    /// <param name="options">The child process settings (shared with thumbnail rendering).</param>
    /// <param name="logger">The logger.</param>
    public ProcessPdfTextExtractor(IOptions<ThumbnailRendererOptions> options, ILogger<ProcessPdfTextExtractor> logger)
    {
        _logger = logger;
        _runner = new PdfChildProcessRunner(options.Value, logger);
        _job = new PdfChildProcessJob<IReadOnlyList<PdfPageText>>(
            Name: "text extraction",
            ModeArguments: [ExtractTextFlag],
            OutputExtension: ".json",
            PermanentError: ErrorMessages.PastPapers.TextExtractionFailed,
            TransientError: ErrorMessages.PastPapers.TextExtractionUnavailable,
            ReadOutput: ReadOutputAsync);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<PdfPageText>>> ExtractPagesAsync(Stream pdf, CancellationToken cancellationToken) =>
        _runner.RunAsync(_job, pdf, cancellationToken);

    /// <summary>
    /// Reads the child's JSON page array with a size cap. Missing, oversized, or malformed output after a clean
    /// exit is deterministic, so it is a permanent failure; I/O errors are transient.
    /// </summary>
    internal async Task<Result<IReadOnlyList<PdfPageText>>> ReadOutputAsync(
        string outputPath, CancellationToken cancellationToken)
    {
        try
        {
            var info = new FileInfo(outputPath);
            if (!info.Exists || info.Length is < 2 or > MaxOutputBytes)
            {
                _logger.LogError("Text extraction output is missing or has an invalid size ({Size} bytes)",
                    info.Exists ? info.Length : 0);
                return Permanent();
            }

            await using var stream = new FileStream(
                outputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
            var pages = await JsonSerializer.DeserializeAsync<List<ExtractedPage>>(stream, JsonOptions, cancellationToken);
            if (pages is null || pages.Count > MaxPages)
            {
                _logger.LogError("Text extraction output has no page array or too many pages");
                return Permanent();
            }

            var result = new List<PdfPageText>(pages.Count);
            var previous = 0;
            foreach (var page in pages)
            {
                // Pages must be strictly increasing and positive, which also rules out duplicates.
                if (page.Page <= previous || page.Text is null)
                {
                    _logger.LogError("Text extraction output has an invalid page entry");
                    return Permanent();
                }

                previous = page.Page;
                result.Add(new PdfPageText(page.Page, page.Text));
            }

            return Result<IReadOnlyList<PdfPageText>>.Success(result);
        }
        catch (JsonException)
        {
            _logger.LogError("Text extraction output is not valid JSON");
            return Permanent();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Reading the text extraction output failed");
            return Result<IReadOnlyList<PdfPageText>>.Failure(
                ErrorMessages.PastPapers.TextExtractionUnavailable, ErrorType.ServiceUnavailable);
        }
    }

    private static Result<IReadOnlyList<PdfPageText>> Permanent() =>
        Result<IReadOnlyList<PdfPageText>>.Failure(ErrorMessages.PastPapers.TextExtractionFailed);

    /// <summary>One element of the child's output array.</summary>
    private sealed record ExtractedPage(int Page, string? Text);
}
