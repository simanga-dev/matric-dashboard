using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Renders thumbnails in the isolated <c>MatricDasbhoard.ThumbnailRenderer</c> child process, so a PDFium crash,
/// hang, or memory blow-up never affects the API process.
/// <para>
/// A process-wide gate allows one render at a time and covers spooling the PDF to a temp file (capped at
/// <see cref="PastPaperUploadRules.MaxFileSizeBytes"/>), so at most one PDF sits in temp. The child is started
/// without a shell, with a minimal environment, a managed heap cap, a hard timeout after which its whole
/// process tree is killed, and an in-child watchdog that fails fast shortly after that timeout in case this
/// process dies first. Both temp files are always deleted.
/// </para>
/// <para>
/// Failure mapping. Permanent <c>Validation</c> (the same file fails the same way again, so a failure marker
/// is written): the invalid-PDF exit code, death by signal after the renderer reported it had started, a
/// timeout, and missing or malformed output after a clean exit. Transient <c>ServiceUnavailable</c> (retried,
/// no marker): the renderer's unexpected-error exit code, any other or unknown exit code (including .NET host
/// errors, whose truncated codes overlap the signal range but come without the start marker), a missing
/// renderer, a failure to start it, and temp file or source I/O errors. A broken deployment therefore never
/// marks papers as failed.
/// </para>
/// </summary>
internal sealed class ProcessPdfThumbnailRenderer(
    IOptions<ThumbnailRendererOptions> options,
    ILogger<ProcessPdfThumbnailRenderer> logger) : IPdfThumbnailRenderer
{
    /// <summary>Renderer exit code for success (mirrors the renderer's <c>Program.ExitSuccess</c>).</summary>
    internal const int ExitSuccess = 0;

    /// <summary>Renderer exit code for a corrupt, encrypted, empty, or oversized PDF.</summary>
    internal const int ExitInvalidPdf = 2;

    /// <summary>Renderer exit code for an argument, platform, or file access error (transient).</summary>
    internal const int ExitUnexpected = 3;

    /// <summary>The renderer's stdout start marker (mirrors the renderer's <c>Program.StartedMarker</c>).</summary>
    internal const string RendererStartedMarker = "matric-thumbnail-renderer:started";

    /// <summary>Watchdog variable read by the renderer (mirrors the renderer's <c>Program.WatchdogEnvironmentVariable</c>).</summary>
    internal const string WatchdogEnvironmentVariable = "MATRIC_THUMBNAIL_WATCHDOG_SECONDS";

    /// <summary>How long after this process's timeout the child's own watchdog terminates it.</summary>
    internal const int WatchdogGraceSeconds = 5;

    /// <summary>The largest thumbnail accepted from the renderer; a 480 px WebP is far smaller.</summary>
    internal const int MaxOutputBytes = 2 * 1024 * 1024;

    /// <summary>The most stdout/stderr characters kept for logging; the rest is drained and discarded.</summary>
    internal const int MaxDiagnosticChars = 2048;

    private const int CopyBufferSize = 81920;
    private static readonly TimeSpan KillWaitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Allows one renderer process at a time per API process, bounding CPU and memory use.
    /// </summary>
    private static readonly SemaphoreSlim RendererGate = new(1, 1);

    /// <summary>Host environment variables passed through to the child; everything else is withheld.</summary>
    private static readonly string[] PassThroughEnvironment = ["PATH", "DOTNET_ROOT"];

    /// <inheritdoc />
    public async Task<Result<byte[]>> RenderFirstPageAsync(Stream pdf, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        string tempRoot;
        try
        {
            tempRoot = ResolveTempRoot(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Thumbnail temp directory is not usable");
            return Transient();
        }

        var id = Guid.NewGuid().ToString("N");
        var inputPath = Path.Combine(tempRoot, $"pdf-thumbnail-{id}.pdf");
        var outputPath = Path.Combine(tempRoot, $"pdf-thumbnail-{id}.webp");

        // The gate covers spooling too, so at most one PDF (bounded by the size limit) sits in temp at a time.
        await RendererGate.WaitAsync(cancellationToken);
        try
        {
            var spooled = await SpoolAsync(pdf, inputPath, cancellationToken);
            if (!spooled.IsSuccess)
            {
                return Result<byte[]>.Failure(
                    spooled.Error ?? ErrorMessages.PastPapers.ThumbnailRenderFailed,
                    spooled.ErrorType ?? ErrorType.Validation);
            }

            var ran = await RunRendererAsync(settings, tempRoot, inputPath, outputPath, cancellationToken);
            return ran.IsSuccess
                ? await ReadOutputAsync(outputPath, cancellationToken)
                : Result<byte[]>.Failure(
                    ran.Error ?? ErrorMessages.PastPapers.ThumbnailRenderFailed, ran.ErrorType ?? ErrorType.Validation);
        }
        finally
        {
            TryDelete(inputPath);
            TryDelete(outputPath);
            RendererGate.Release();
        }
    }

    /// <summary>
    /// Returns the configured temp directory (created if needed) or the system temp directory.
    /// </summary>
    private static string ResolveTempRoot(ThumbnailRendererOptions settings)
    {
        if (string.IsNullOrWhiteSpace(settings.TempDirectory))
        {
            return Path.GetTempPath();
        }

        return Directory.CreateDirectory(settings.TempDirectory).FullName;
    }

    /// <summary>
    /// Copies the PDF to <paramref name="path"/>, stopping as soon as the size limit is exceeded.
    /// </summary>
    private async Task<Result> SpoolAsync(Stream pdf, string path, CancellationToken cancellationToken)
    {
        if (pdf.CanSeek && pdf.Length - pdf.Position > PastPaperUploadRules.MaxFileSizeBytes)
        {
            logger.LogWarning("PDF thumbnail rejected: document is {Size} bytes, above the limit",
                pdf.Length - pdf.Position);
            return Result.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
        }

        try
        {
            await using var spool = new FileStream(
                path, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.Asynchronous);

            var buffer = new byte[CopyBufferSize];
            long total = 0;
            int read;
            while ((read = await pdf.ReadAsync(buffer, cancellationToken)) > 0)
            {
                total += read;
                if (total > PastPaperUploadRules.MaxFileSizeBytes)
                {
                    logger.LogWarning("PDF thumbnail rejected: document exceeds {Limit} bytes",
                        PastPaperUploadRules.MaxFileSizeBytes);
                    return Result.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
                }

                await spool.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            return Result.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Source read errors (network) and temp file errors are both transient from the caller's view.
            logger.LogError(ex, "PDF thumbnail spooling failed; is the temp directory writable?");
            return Result.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }
    }

    /// <summary>
    /// Runs the renderer on the spooled file and maps its outcome. Cancellation by the caller kills the child
    /// and is rethrown; a timeout kills the child and is a permanent failure.
    /// </summary>
    private async Task<Result> RunRendererAsync(
        ThumbnailRendererOptions settings, string workingDirectory, string inputPath, string outputPath,
        CancellationToken cancellationToken)
    {
        var rendererPath = Path.GetFullPath(settings.RendererPath, AppContext.BaseDirectory);
        if (!File.Exists(rendererPath))
        {
            logger.LogError("Thumbnail renderer not found at '{RendererPath}'", rendererPath);
            return Result.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }

        var startInfo = CreateStartInfo(
            rendererPath, settings.HeapLimitMb, settings.TimeoutSeconds, workingDirectory, inputPath, outputPath);
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                logger.LogError("Thumbnail renderer at '{RendererPath}' did not start", rendererPath);
                return Result.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            logger.LogError(ex, "Thumbnail renderer at '{RendererPath}' failed to start", rendererPath);
            return Result.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }

        process.StandardInput.Close();
        var stdout = ReadCappedAsync(process.StandardOutput);
        var stderr = ReadCappedAsync(process.StandardError);

        var timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            await KillTreeAsync(process);
            cancellationToken.ThrowIfCancellationRequested();

            logger.LogWarning("Thumbnail renderer timed out after {Timeout}s and was killed; stderr: {Stderr}",
                settings.TimeoutSeconds, await DrainAsync(stderr));
            return Result.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
        }

        var errorText = await DrainAsync(stderr);
        var outputText = await DrainAsync(stdout);
        return MapExitCode(process.ExitCode, outputText.StartsWith(RendererStartedMarker, StringComparison.Ordinal),
            errorText);
    }

    /// <summary>
    /// Maps the renderer's exit code. On Unix a signal-terminated child reports 128 + signal (139 for SIGSEGV,
    /// 137 for SIGKILL from the OOM killer); that is only trusted as a crash when the renderer printed its start
    /// marker, because .NET host failures exit with truncated codes in the same range before any managed code
    /// runs. Everything unrecognised is transient so a broken deployment cannot mark papers as failed.
    /// </summary>
    internal Result MapExitCode(int exitCode, bool rendererStarted, string errorText)
    {
        switch (exitCode)
        {
            case ExitSuccess:
                return Result.Success();
            case ExitInvalidPdf:
                logger.LogWarning("Thumbnail renderer rejected the PDF: {Stderr}", errorText);
                return Result.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
            case > 128 and <= 128 + 64 when rendererStarted:
                logger.LogError("Thumbnail renderer crashed (exit code {ExitCode}); stderr: {Stderr}",
                    exitCode, errorText);
                return Result.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
            default:
                logger.LogError(
                    "Thumbnail renderer failed with exit code {ExitCode} (started: {Started}); treating as transient; stderr: {Stderr}",
                    exitCode, rendererStarted, errorText);
                return Result.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);
        }
    }

    /// <summary>
    /// Builds the child's start info: no shell, arguments via <see cref="ProcessStartInfo.ArgumentList"/>,
    /// redirected standard streams, and an allow-listed environment with the heap cap, the watchdog deadline
    /// (<paramref name="timeoutSeconds"/> plus <see cref="WatchdogGraceSeconds"/>), and diagnostics off.
    /// A <c>.dll</c> runs under the <c>dotnet</c> host. Options validation only admits a <c>.dll</c> under the
    /// API folder, so the direct-executable branch is reachable only when options are constructed in code
    /// (the tests use it for shell-script stand-ins).
    /// </summary>
    internal static ProcessStartInfo CreateStartInfo(
        string rendererPath, int heapLimitMb, int timeoutSeconds, string workingDirectory, string inputPath,
        string outputPath)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory
        };

        if (rendererPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.FileName = ResolveDotnetHost();
            startInfo.ArgumentList.Add(rendererPath);
        }
        else
        {
            startInfo.FileName = rendererPath;
        }

        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add(outputPath);

        startInfo.Environment.Clear();
        foreach (var name in PassThroughEnvironment)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                startInfo.Environment[name] = value;
            }
        }

        startInfo.Environment["DOTNET_GCHeapHardLimit"] =
            ((long)heapLimitMb * 1024 * 1024).ToString("X", CultureInfo.InvariantCulture);
        startInfo.Environment[WatchdogEnvironmentVariable] =
            (timeoutSeconds + WatchdogGraceSeconds).ToString(CultureInfo.InvariantCulture);
        startInfo.Environment["DOTNET_gcServer"] = "0";
        startInfo.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";
        // No diagnostic IPC socket or debugger pipe: less attack surface, nothing written to a read-only FS.
        startInfo.Environment["DOTNET_EnableDiagnostics"] = "0";
        startInfo.Environment["TMPDIR"] = workingDirectory;
        return startInfo;
    }

    /// <summary>
    /// Returns the <c>dotnet</c> host: the current process when the API itself runs under it (the container
    /// case), else the SDK-provided <c>DOTNET_HOST_PATH</c>, else <c>dotnet</c> from <c>PATH</c>.
    /// </summary>
    private static string ResolveDotnetHost()
    {
        var current = Environment.ProcessPath;
        if (current is not null
            && string.Equals(Path.GetFileNameWithoutExtension(current), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        var sdkHost = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return sdkHost is { Length: > 0 } && File.Exists(sdkHost) ? sdkHost : "dotnet";
    }

    /// <summary>
    /// Reads a redirected stream to the end, keeping at most <see cref="MaxDiagnosticChars"/> characters.
    /// Reading continues past the cap so the child never blocks on a full pipe.
    /// </summary>
    private static async Task<string> ReadCappedAsync(StreamReader reader)
    {
        var kept = new StringBuilder();
        var buffer = new char[1024];
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory())) > 0)
        {
            var room = MaxDiagnosticChars - kept.Length;
            if (room > 0)
            {
                kept.Append(buffer, 0, Math.Min(room, read));
            }

            truncated |= read > room;
        }

        return truncated ? kept.Append(" [truncated]").ToString() : kept.ToString();
    }

    /// <summary>
    /// Awaits a stream reader briefly; once the child is gone its pipes close, so this normally completes at
    /// once. A reader that is still blocked (a grandchild holding the pipe) is abandoned.
    /// </summary>
    private static async Task<string> DrainAsync(Task<string> reader)
    {
        try
        {
            return await reader.WaitAsync(KillWaitTimeout);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Kills the child and all of its descendants, then waits briefly for the exit to be observed.
    /// </summary>
    private async Task KillTreeAsync(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (Win32Exception ex)
        {
            logger.LogError(ex, "Failed to kill the thumbnail renderer process tree");
        }

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(KillWaitTimeout);
        }
        catch (TimeoutException)
        {
            logger.LogError("Thumbnail renderer did not exit within {Timeout} after being killed", KillWaitTimeout);
        }
    }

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
                logger.LogError("Thumbnail renderer output is missing or has an invalid size ({Size} bytes)",
                    info.Exists ? info.Length : 0);
                return Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
            }

            var data = await File.ReadAllBytesAsync(outputPath, cancellationToken);
            if (!IsWebP(data))
            {
                logger.LogError("Thumbnail renderer output is not a WebP image");
                return Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed);
            }

            return Result<byte[]>.Success(data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Reading the thumbnail renderer output failed");
            return Transient();
        }
    }

    /// <summary>
    /// Returns whether <paramref name="data"/> starts with a RIFF container of type WEBP.
    /// </summary>
    internal static bool IsWebP(ReadOnlySpan<byte> data) =>
        data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8);

    private static Result<byte[]> Transient() =>
        Result<byte[]>.Failure(ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable);

    /// <summary>
    /// Deletes a temp file if it exists. Failures are logged and otherwise ignored.
    /// </summary>
    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Failed to delete thumbnail temp file");
        }
    }
}
