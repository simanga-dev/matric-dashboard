using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Services;

/// <summary>
/// Describes one kind of work done by the isolated <c>MatricDasbhoard.ThumbnailRenderer</c> child process.
/// </summary>
/// <typeparam name="T">The value read from the child's output file.</typeparam>
/// <param name="Name">A short name for log messages (for example "thumbnail").</param>
/// <param name="ModeArguments">Arguments placed before the input and output paths (empty for thumbnails).</param>
/// <param name="OutputExtension">The temp output file extension, including the dot.</param>
/// <param name="PermanentError">The client-safe message for a permanent, document-caused failure.</param>
/// <param name="TransientError">The client-safe message for a transient, environment-caused failure.</param>
/// <param name="ReadOutput">
/// Reads and validates the output file after a clean exit. Must map malformed output to a permanent
/// (<c>Validation</c>) failure and I/O errors to a transient (<c>ServiceUnavailable</c>) failure.
/// </param>
internal sealed record PdfChildProcessJob<T>(
    string Name,
    IReadOnlyList<string> ModeArguments,
    string OutputExtension,
    string PermanentError,
    string TransientError,
    Func<string, CancellationToken, Task<Result<T>>> ReadOutput);

/// <summary>
/// Runs the isolated <c>MatricDasbhoard.ThumbnailRenderer</c> child process on one PDF, so a parser crash, hang,
/// or memory blow-up never affects the API process. Shared by <see cref="ProcessPdfThumbnailRenderer"/> and
/// <see cref="ProcessPdfTextExtractor"/>.
/// <para>
/// A process-wide gate allows one child at a time (across both kinds of work) and covers spooling the PDF to a
/// temp file (capped at <see cref="PastPaperUploadRules.MaxFileSizeBytes"/>), so at most one PDF sits in temp.
/// The child is started without a shell, with a minimal environment, a managed heap cap, a hard timeout after
/// which its whole process tree is killed, and an in-child watchdog that fails fast shortly after that timeout
/// in case this process dies first. Both temp files are always deleted.
/// </para>
/// <para>
/// Failure mapping. Permanent <c>Validation</c> (the same file fails the same way again): the invalid-PDF exit
/// code, death by signal after the child reported it had started, a timeout, and missing or malformed output
/// after a clean exit. Transient <c>ServiceUnavailable</c> (retried): the child's unexpected-error exit code,
/// any other or unknown exit code (including .NET host errors, whose truncated codes overlap the signal range
/// but come without the start marker), a missing executable, a failure to start it, and temp file or source
/// I/O errors. A broken deployment therefore never marks papers as failed.
/// </para>
/// </summary>
/// <param name="options">The child process settings.</param>
/// <param name="logger">The owning service's logger.</param>
internal sealed class PdfChildProcessRunner(ThumbnailRendererOptions options, ILogger logger)
{
    /// <summary>Child exit code for success (mirrors the renderer's <c>Program.ExitSuccess</c>).</summary>
    internal const int ExitSuccess = 0;

    /// <summary>Child exit code for a corrupt, encrypted, empty, or oversized PDF.</summary>
    internal const int ExitInvalidPdf = 2;

    /// <summary>Child exit code for an argument, platform, or file access error (transient).</summary>
    internal const int ExitUnexpected = 3;

    /// <summary>The child's stdout start marker (mirrors the renderer's <c>Program.StartedMarker</c>).</summary>
    internal const string StartedMarker = "matric-thumbnail-renderer:started";

    /// <summary>Watchdog variable read by the child (mirrors the renderer's <c>Program.WatchdogEnvironmentVariable</c>).</summary>
    internal const string WatchdogEnvironmentVariable = "MATRIC_THUMBNAIL_WATCHDOG_SECONDS";

    /// <summary>How long after this process's timeout the child's own watchdog terminates it.</summary>
    internal const int WatchdogGraceSeconds = 5;

    /// <summary>The most stdout/stderr characters kept for logging; the rest is drained and discarded.</summary>
    internal const int MaxDiagnosticChars = 2048;

    private const int CopyBufferSize = 81920;
    private static readonly TimeSpan KillWaitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Allows one child process at a time per API process, bounding CPU and memory use.
    /// </summary>
    private static readonly SemaphoreSlim ChildGate = new(1, 1);

    /// <summary>Host environment variables passed through to the child; everything else is withheld.</summary>
    private static readonly string[] PassThroughEnvironment = ["PATH", "DOTNET_ROOT"];

    /// <summary>
    /// Spools <paramref name="pdf"/> to a temp file, runs the child on it, and reads its output with
    /// <see cref="PdfChildProcessJob{T}.ReadOutput"/>. Cancellation by the caller kills the child and is rethrown.
    /// </summary>
    /// <param name="job">What the child should do and how to read its output.</param>
    /// <param name="pdf">The PDF content, read from its current position and not disposed.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The output value, or a permanent or transient failure as described on the class.</returns>
    public async Task<Result<T>> RunAsync<T>(
        PdfChildProcessJob<T> job, Stream pdf, CancellationToken cancellationToken)
    {
        string tempRoot;
        try
        {
            tempRoot = ResolveTempRoot();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "PDF {Job} temp directory is not usable", job.Name);
            return Result<T>.Failure(job.TransientError, ErrorType.ServiceUnavailable);
        }

        var id = Guid.NewGuid().ToString("N");
        var inputPath = Path.Combine(tempRoot, $"pdf-child-{id}.pdf");
        var outputPath = Path.Combine(tempRoot, $"pdf-child-{id}{job.OutputExtension}");

        // The gate covers spooling too, so at most one PDF (bounded by the size limit) sits in temp at a time.
        await ChildGate.WaitAsync(cancellationToken);
        try
        {
            var spooled = await SpoolAsync(job, pdf, inputPath, cancellationToken);
            if (!spooled.IsSuccess)
            {
                return Result<T>.Failure(spooled.Error ?? job.PermanentError, spooled.ErrorType ?? ErrorType.Validation);
            }

            var ran = await RunChildAsync(job, tempRoot, inputPath, outputPath, cancellationToken);
            return ran.IsSuccess
                ? await job.ReadOutput(outputPath, cancellationToken)
                : Result<T>.Failure(ran.Error ?? job.PermanentError, ran.ErrorType ?? ErrorType.Validation);
        }
        finally
        {
            TryDelete(inputPath);
            TryDelete(outputPath);
            ChildGate.Release();
        }
    }

    /// <summary>
    /// Returns the configured temp directory (created if needed) or the system temp directory.
    /// </summary>
    private string ResolveTempRoot()
    {
        if (string.IsNullOrWhiteSpace(options.TempDirectory))
        {
            return Path.GetTempPath();
        }

        return Directory.CreateDirectory(options.TempDirectory).FullName;
    }

    /// <summary>
    /// Copies the PDF to <paramref name="path"/>, stopping as soon as the size limit is exceeded.
    /// </summary>
    private async Task<Result> SpoolAsync<T>(
        PdfChildProcessJob<T> job, Stream pdf, string path, CancellationToken cancellationToken)
    {
        if (pdf.CanSeek && pdf.Length - pdf.Position > PastPaperUploadRules.MaxFileSizeBytes)
        {
            logger.LogWarning("PDF {Job} rejected: document is {Size} bytes, above the limit",
                job.Name, pdf.Length - pdf.Position);
            return Result.Failure(job.PermanentError);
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
                    logger.LogWarning("PDF {Job} rejected: document exceeds {Limit} bytes",
                        job.Name, PastPaperUploadRules.MaxFileSizeBytes);
                    return Result.Failure(job.PermanentError);
                }

                await spool.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            return Result.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Source read errors (network) and temp file errors are both transient from the caller's view.
            logger.LogError(ex, "PDF {Job} spooling failed; is the temp directory writable?", job.Name);
            return Result.Failure(job.TransientError, ErrorType.ServiceUnavailable);
        }
    }

    /// <summary>
    /// Runs the child on the spooled file and maps its outcome. Cancellation by the caller kills the child
    /// and is rethrown; a timeout kills the child and is a permanent failure.
    /// </summary>
    private async Task<Result> RunChildAsync<T>(
        PdfChildProcessJob<T> job, string workingDirectory, string inputPath, string outputPath,
        CancellationToken cancellationToken)
    {
        var executablePath = Path.GetFullPath(options.RendererPath, AppContext.BaseDirectory);
        if (!File.Exists(executablePath))
        {
            logger.LogError("PDF child process not found at '{RendererPath}'", executablePath);
            return Result.Failure(job.TransientError, ErrorType.ServiceUnavailable);
        }

        var startInfo = CreateStartInfo(executablePath, options.HeapLimitMb, options.TimeoutSeconds, workingDirectory,
            [.. job.ModeArguments, inputPath, outputPath]);
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                logger.LogError("PDF child process at '{RendererPath}' did not start", executablePath);
                return Result.Failure(job.TransientError, ErrorType.ServiceUnavailable);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            logger.LogError(ex, "PDF child process at '{RendererPath}' failed to start", executablePath);
            return Result.Failure(job.TransientError, ErrorType.ServiceUnavailable);
        }

        process.StandardInput.Close();
        var stdout = ReadCappedAsync(process.StandardOutput);
        var stderr = ReadCappedAsync(process.StandardError);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            await KillTreeAsync(process);
            cancellationToken.ThrowIfCancellationRequested();

            logger.LogWarning("PDF {Job} child process timed out after {Timeout}s and was killed; stderr: {Stderr}",
                job.Name, options.TimeoutSeconds, await DrainAsync(stderr));
            return Result.Failure(job.PermanentError);
        }

        var errorText = await DrainAsync(stderr);
        var outputText = await DrainAsync(stdout);
        return MapExitCode(job, process.ExitCode, outputText.StartsWith(StartedMarker, StringComparison.Ordinal),
            errorText);
    }

    /// <summary>
    /// Maps the child's exit code. On Unix a signal-terminated child reports 128 + signal (139 for SIGSEGV,
    /// 137 for SIGKILL from the OOM killer); that is only trusted as a crash when the child printed its start
    /// marker, because .NET host failures exit with truncated codes in the same range before any managed code
    /// runs. Everything unrecognised is transient so a broken deployment cannot mark papers as failed.
    /// </summary>
    internal Result MapExitCode<T>(PdfChildProcessJob<T> job, int exitCode, bool childStarted, string errorText)
    {
        switch (exitCode)
        {
            case ExitSuccess:
                return Result.Success();
            case ExitInvalidPdf:
                logger.LogWarning("PDF {Job} child process rejected the PDF: {Stderr}", job.Name, errorText);
                return Result.Failure(job.PermanentError);
            case > 128 and <= 128 + 64 when childStarted:
                logger.LogError("PDF {Job} child process crashed (exit code {ExitCode}); stderr: {Stderr}",
                    job.Name, exitCode, errorText);
                return Result.Failure(job.PermanentError);
            default:
                logger.LogError(
                    "PDF {Job} child process failed with exit code {ExitCode} (started: {Started}); treating as transient; stderr: {Stderr}",
                    job.Name, exitCode, childStarted, errorText);
                return Result.Failure(job.TransientError, ErrorType.ServiceUnavailable);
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
        string executablePath, int heapLimitMb, int timeoutSeconds, string workingDirectory,
        IReadOnlyList<string> arguments)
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

        if (executablePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.FileName = ResolveDotnetHost();
            startInfo.ArgumentList.Add(executablePath);
        }
        else
        {
            startInfo.FileName = executablePath;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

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
            logger.LogError(ex, "Failed to kill the PDF child process tree");
        }

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(KillWaitTimeout);
        }
        catch (TimeoutException)
        {
            logger.LogError("PDF child process did not exit within {Timeout} after being killed", KillWaitTimeout);
        }
    }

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
            logger.LogWarning(ex, "Failed to delete PDF child process temp file");
        }
    }
}
