using System.Diagnostics;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Renders thumbnails in the isolated <c>MatricDasbhoard.ThumbnailRenderer</c> child process, so a PDFium crash,
/// hang, or memory blow-up never affects the API process. Process isolation, the one-at-a-time gate, temp file
/// handling, and the exit code mapping live in <see cref="PdfChildProcessRunner"/>; this class adds the
/// thumbnail mode and validates the WebP output. Permanent failures carry
/// <see cref="ErrorMessages.PastPapers.ThumbnailRenderFailed"/> (a failure marker is written by the caller);
/// transient ones carry <see cref="ErrorMessages.PastPapers.ThumbnailStorageFailed"/>.
/// </summary>
internal sealed class ProcessPdfThumbnailRenderer : IPdfThumbnailRenderer
{
    /// <summary>The child's stdout start marker (mirrors the renderer's <c>Program.StartedMarker</c>).</summary>
    internal const string RendererStartedMarker = PdfChildProcessRunner.StartedMarker;

    /// <summary>Watchdog variable read by the renderer (mirrors the renderer's <c>Program.WatchdogEnvironmentVariable</c>).</summary>
    internal const string WatchdogEnvironmentVariable = PdfChildProcessRunner.WatchdogEnvironmentVariable;

    /// <summary>The largest thumbnail accepted from the renderer; a 480 px WebP is far smaller.</summary>
    internal const int MaxOutputBytes = 2 * 1024 * 1024;

    private readonly PdfChildProcessRunner _runner;
    private readonly ILogger<ProcessPdfThumbnailRenderer> _logger;
    private readonly PdfChildProcessJob<byte[]> _job;

    /// <summary>
    /// Creates the renderer.
    /// </summary>
    /// <param name="options">The child process settings.</param>
    /// <param name="logger">The logger.</param>
    public ProcessPdfThumbnailRenderer(
        IOptions<ThumbnailRendererOptions> options, ILogger<ProcessPdfThumbnailRenderer> logger)
    {
        _logger = logger;
        _runner = new PdfChildProcessRunner(options.Value, logger);
        _job = new PdfChildProcessJob<byte[]>(
            Name: "thumbnail",
            ModeArguments: [],
            OutputExtension: ".webp",
            PermanentError: ErrorMessages.PastPapers.ThumbnailRenderFailed,
            TransientError: ErrorMessages.PastPapers.ThumbnailStorageFailed,
            ReadOutput: ReadOutputAsync);
    }

    /// <inheritdoc />
    public Task<Result<byte[]>> RenderFirstPageAsync(Stream pdf, CancellationToken cancellationToken) =>
        _runner.RunAsync(_job, pdf, cancellationToken);

    /// <summary>
    /// Maps the renderer's exit code (see <see cref="PdfChildProcessRunner.MapExitCode{T}"/>).
    /// </summary>
    internal Result MapExitCode(int exitCode, bool rendererStarted, string errorText) =>
        _runner.MapExitCode(_job, exitCode, rendererStarted, errorText);

    /// <summary>
    /// Builds the renderer's start info for thumbnail mode (see <see cref="PdfChildProcessRunner.CreateStartInfo"/>).
    /// </summary>
    internal static ProcessStartInfo CreateStartInfo(
        string rendererPath, int heapLimitMb, int timeoutSeconds, string workingDirectory, string inputPath,
        string outputPath) =>
        PdfChildProcessRunner.CreateStartInfo(
            rendererPath, heapLimitMb, timeoutSeconds, workingDirectory, [inputPath, outputPath]);

    /// <summary>
    /// Reads the rendered image with a size cap and checks the RIFF/WEBP signature. A missing, oversized, or
    /// malformed file after a successful exit is deterministic, so it is a permanent failure.
    /// </summary>
    private async Task<Result<byte[]>> ReadOutputAsync(string outputPath, CancellationToken cancellationToken)
    {
        try
        {
            var info = new FileInfo(outputPath);
            if (!info.Exists || info.Length is < 12 or > MaxOutputBytes)
            {
                _logger.LogError("Thumbnail renderer output is missing or has an invalid size ({Size} bytes)",
                    info.Exists ? info.Length : 0);
                return Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
            }

            var data = await File.ReadAllBytesAsync(outputPath, cancellationToken);
            if (!IsWebP(data))
            {
                _logger.LogError("Thumbnail renderer output is not a WebP image");
                return Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
            }

            return Result<byte[]>.Success(data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Reading the thumbnail renderer output failed");
            return Result<byte[]>.Failure(
                ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }
    }

    /// <summary>
    /// Returns whether <paramref name="data"/> starts with a RIFF container of type WEBP.
    /// </summary>
    internal static bool IsWebP(ReadOnlySpan<byte> data) =>
        data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8);
}
