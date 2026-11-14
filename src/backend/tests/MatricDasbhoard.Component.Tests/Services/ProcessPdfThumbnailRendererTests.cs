using System.Diagnostics;
using System.Globalization;
using System.Text;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Component.Tests.Fixtures;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>
/// Runs the real <c>MatricDasbhoard.ThumbnailRenderer</c> child process (copied next to the tests by
/// ThumbnailRenderer.targets) and shell-script stand-ins for hangs and crashes. Every test uses its own temp
/// directory, so temp file cleanup is asserted without interference from other tests.
/// </summary>
public sealed class ProcessPdfThumbnailRendererTests : IDisposable
{
    /// <summary>The same relative path as the appsettings default, resolved against the test output folder.</summary>
    private const string RealRenderer = "thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll";

    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "thumbnail-renderer-tests-" + Guid.NewGuid().ToString("N"));

    private readonly string _scriptRoot;

    public ProcessPdfThumbnailRendererTests()
    {
        _scriptRoot = Directory.CreateDirectory(Path.Combine(_tempRoot + "-scripts")).FullName;
    }

    public void Dispose()
    {
        foreach (var dir in new[] { _tempRoot, _scriptRoot })
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private ProcessPdfThumbnailRenderer Create(string rendererPath = RealRenderer, int timeoutSeconds = 30) =>
        new(Options.Create(new ThumbnailRendererOptions
        {
            RendererPath = rendererPath,
            TimeoutSeconds = timeoutSeconds,
            HeapLimitMb = 256,
            TempDirectory = _tempRoot
        }), NullLogger<ProcessPdfThumbnailRenderer>.Instance);

    private void AssertTempFilesDeleted() =>
        Assert.Empty(Directory.Exists(_tempRoot) ? Directory.GetFiles(_tempRoot) : []);

    private static void AssertWebP(byte[] data, int expectedLongSide, bool portrait)
    {
        Assert.True(ProcessPdfThumbnailRenderer.IsWebP(data));
        using var bitmap = SKBitmap.Decode(data);
        Assert.NotNull(bitmap);
        Assert.Equal(expectedLongSide, portrait ? bitmap.Height : bitmap.Width);
        Assert.True(Math.Max(bitmap.Width, bitmap.Height) <= PastPaperThumbnailRules.MaxDimension);
    }

    /// <summary>Writes an executable POSIX shell script that stands in for the renderer.</summary>
    private string WriteScript(string name, string body)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("These tests need a POSIX shell.");
        }

        var path = Path.Combine(_scriptRoot, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    /// <summary>Returns whether a process is gone or a zombie (dead, waiting to be reaped).</summary>
    private static bool IsDead(int pid)
    {
        var stat = $"/proc/{pid}/stat";
        if (!File.Exists(stat))
        {
            return true;
        }

        try
        {
            var text = File.ReadAllText(stat);
            return text[text.LastIndexOf(')') + 2] is 'Z' or 'X';
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static async Task<bool> WaitUntilDeadAsync(int pid)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (IsDead(pid))
            {
                return true;
            }

            await Task.Delay(100);
        }

        return false;
    }

    [Fact]
    public async Task Render_PortraitPdf_ReturnsWebPBoundedByHeight()
    {
        using var pdf = new MemoryStream(MinimalPdf.Create(612, 792));

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        AssertWebP(result.Value, expectedLongSide: 480, portrait: true);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_LandscapePdf_ReturnsWebPBoundedByWidth()
    {
        using var pdf = new MemoryStream(MinimalPdf.Create(842, 595));

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        AssertWebP(result.Value, expectedLongSide: 480, portrait: false);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_NonSeekableMultiPageStream_RendersFirstPage()
    {
        await using var pdf = new NonSeekableStream(MinimalPdf.Create(pageCount: 3));

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        AssertWebP(result.Value, expectedLongSide: 480, portrait: true);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_CorruptPdf_ReturnsPermanentFailure()
    {
        using var pdf = new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.7\nthis is not a real document\n%%EOF"));

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.ThumbnailRenderFailed, result.Error);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_ZeroPagePdf_ReturnsPermanentFailure()
    {
        using var pdf = new MemoryStream(MinimalPdf.Create(pageCount: 0));

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_SeekableStreamAboveSizeLimit_ReturnsPermanentFailureWithoutReading()
    {
        await using var pdf = new OversizedStream();

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.False(pdf.WasRead);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_RendererMissing_ReturnsTransientFailure()
    {
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(Path.Combine(_scriptRoot, "missing", "Renderer.dll"))
            .RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.ThumbnailStorageFailed, result.Error);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_RendererNotExecutable_ReturnsTransientFailure()
    {
        var path = Path.Combine(_scriptRoot, "not-executable");
        await File.WriteAllTextAsync(path, "plain text");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(path).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_SourceReadError_ReturnsTransientFailure()
    {
        await using var pdf = new FailingStream();

        var result = await Create().RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_TempDirectoryUnusable_ReturnsTransientFailure()
    {
        var blocker = Path.Combine(_scriptRoot, "file-not-dir");
        await File.WriteAllTextAsync(blocker, "x");
        var sut = new ProcessPdfThumbnailRenderer(Options.Create(new ThumbnailRendererOptions
        {
            RendererPath = RealRenderer,
            TempDirectory = Path.Combine(blocker, "sub")
        }), NullLogger<ProcessPdfThumbnailRenderer>.Instance);
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await sut.RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Fact]
    public async Task Render_Timeout_KillsWholeProcessTreeAndReturnsPermanentFailure()
    {
        var pidFile = Path.Combine(_scriptRoot, "sleep.pid");
        var script = WriteScript("hang.sh", $"sleep 60 &\necho $! > '{pidFile}'\nwait");
        using var pdf = new MemoryStream(MinimalPdf.Create());
        var stopwatch = Stopwatch.StartNew();

        var result = await Create(script, timeoutSeconds: 1).RenderFirstPageAsync(pdf, CancellationToken.None);

        stopwatch.Stop();
        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20), $"took {stopwatch.Elapsed}");
        var grandchild = int.Parse((await File.ReadAllTextAsync(pidFile)).Trim(), CultureInfo.InvariantCulture);
        Assert.True(await WaitUntilDeadAsync(grandchild), "the renderer's child process survived the timeout");
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_RendererCrashesWithSignal_ReturnsPermanentFailure()
    {
        var script = WriteScript("crash.sh", $"echo '{ProcessPdfThumbnailRenderer.RendererStartedMarker}'\necho 'boom' >&2\nkill -SEGV $$");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(script).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_SignalBeforeRendererStarted_ReturnsTransientFailure()
    {
        var script = WriteScript("early-crash.sh", "kill -SEGV $$");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(script).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Theory]
    [InlineData(3)]
    [InlineData(1)]
    [InlineData(150)]
    [InlineData(131)]
    public async Task Render_UnexpectedOrHostErrorExitCode_ReturnsTransientFailure(int exitCode)
    {
        var script = WriteScript($"exit-{exitCode}.sh", $"exit {exitCode}");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(script).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_UnexpectedExitAfterStart_ReturnsTransientFailure()
    {
        var script = WriteScript("started-exit-3.sh", $"echo '{ProcessPdfThumbnailRenderer.RendererStartedMarker}'\nexit 3");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(script).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Theory]
    [InlineData(0, true, null)]
    [InlineData(0, false, null)]
    [InlineData(2, false, ErrorType.Validation)]
    [InlineData(2, true, ErrorType.Validation)]
    [InlineData(139, true, ErrorType.Validation)]
    [InlineData(137, true, ErrorType.Validation)]
    [InlineData(134, true, ErrorType.Validation)]
    [InlineData(139, false, ErrorType.ServiceUnavailable)]
    [InlineData(150, false, ErrorType.ServiceUnavailable)]
    [InlineData(3, true, ErrorType.ServiceUnavailable)]
    [InlineData(1, true, ErrorType.ServiceUnavailable)]
    [InlineData(255, true, ErrorType.ServiceUnavailable)]
    public void MapExitCode_OnlyDeterministicOutcomesArePermanent(int exitCode, bool started, ErrorType? expected)
    {
        var result = Create().MapExitCode(exitCode, started, string.Empty);

        Assert.Equal(expected is null, result.IsSuccess);
        Assert.Equal(expected, result.ErrorType);
    }

    [Fact]
    public async Task Render_ExitZeroWithoutWebP_ReturnsPermanentFailure()
    {
        var script = WriteScript("bad-output.sh", "printf 'not an image at all' > \"$2\"");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(script).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_ExcessiveStderr_IsDrainedWithoutBlocking()
    {
        var script = WriteScript("noisy.sh", "head -c 1000000 /dev/zero | tr '\\0' 'x' >&2\nexit 2");
        using var pdf = new MemoryStream(MinimalPdf.Create());

        var result = await Create(script, timeoutSeconds: 20).RenderFirstPageAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Render_Cancelled_KillsChildAndThrows()
    {
        var pidFile = Path.Combine(_scriptRoot, "cancel.pid");
        var script = WriteScript("slow.sh", $"echo $$ > '{pidFile}'\nsleep 60");
        using var pdf = new MemoryStream(MinimalPdf.Create());
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create(script).RenderFirstPageAsync(pdf, cts.Token));

        var child = int.Parse((await File.ReadAllTextAsync(pidFile)).Trim(), CultureInfo.InvariantCulture);
        Assert.True(await WaitUntilDeadAsync(child), "the renderer survived cancellation");
        AssertTempFilesDeleted();
    }

    [Fact]
    public void StartInfo_DllRunsUnderDotnetHostWithoutShellAndWithMinimalEnvironment()
    {
        var startInfo = ProcessPdfThumbnailRenderer.CreateStartInfo(
            "/app/thumbnail-renderer/R.dll", 128, 30, "/tmp", "/tmp/in put.pdf", "/tmp/out;rm -rf.webp");

        Assert.False(startInfo.UseShellExecute);
        Assert.Equal("dotnet", Path.GetFileNameWithoutExtension(startInfo.FileName));
        Assert.Equal(["/app/thumbnail-renderer/R.dll", "/tmp/in put.pdf", "/tmp/out;rm -rf.webp"], startInfo.ArgumentList);
        Assert.Equal("8000000", startInfo.Environment["DOTNET_GCHeapHardLimit"]);
        Assert.Equal("0", startInfo.Environment["DOTNET_EnableDiagnostics"]);
        Assert.Equal("35", startInfo.Environment[ProcessPdfThumbnailRenderer.WatchdogEnvironmentVariable]);
        Assert.DoesNotContain(startInfo.Environment.Keys, k => k.Contains("ConnectionStrings", StringComparison.Ordinal)
            || k.StartsWith("ASPNETCORE_", StringComparison.Ordinal) || k.StartsWith("FileStorage", StringComparison.Ordinal));
        Assert.All(startInfo.Environment.Keys, k => Assert.Contains(k,
            new[] { "PATH", "DOTNET_ROOT", "DOTNET_GCHeapHardLimit", "DOTNET_gcServer",
                "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "DOTNET_EnableDiagnostics", "TMPDIR",
                ProcessPdfThumbnailRenderer.WatchdogEnvironmentVariable }));
    }

    [Fact]
    public void StartInfo_ExecutableRunsDirectly()
    {
        var startInfo = ProcessPdfThumbnailRenderer.CreateStartInfo("/opt/renderer", 256, 30, "/tmp", "/tmp/a.pdf", "/tmp/a.webp");

        Assert.Equal("/opt/renderer", startInfo.FileName);
        Assert.Equal(["/tmp/a.pdf", "/tmp/a.webp"], startInfo.ArgumentList);
    }

    [Fact]
    public async Task Watchdog_StuckRenderer_FailsFastOnItsOwn()
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("This test needs mkfifo.");
        }

        // Opening a FIFO with no writer blocks forever, standing in for a renderer stuck in native code.
        Directory.CreateDirectory(_tempRoot);
        var fifo = Path.Combine(_tempRoot, "stuck.pdf");
        using (var mkfifo = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { fifo } }))
        {
            Assert.NotNull(mkfifo);
            await mkfifo.WaitForExitAsync();
            Assert.Equal(0, mkfifo.ExitCode);
        }

        var startInfo = ProcessPdfThumbnailRenderer.CreateStartInfo(
            Path.GetFullPath(RealRenderer, AppContext.BaseDirectory), 256, 30, _tempRoot, fifo,
            Path.Combine(_tempRoot, "stuck.webp"));
        startInfo.Environment[ProcessPdfThumbnailRenderer.WatchdogEnvironmentVariable] = "1";
        using var child = Process.Start(startInfo);
        Assert.NotNull(child);
        child.StandardInput.Close();
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await child.WaitForExitAsync(guard.Token);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }

        Assert.StartsWith(ProcessPdfThumbnailRenderer.RendererStartedMarker, await stdout, StringComparison.Ordinal);
        Assert.True(child.ExitCode > 128, $"expected death by signal, got {child.ExitCode}: {await stderr}");
    }

    [Theory]
    [InlineData("thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll", true)]
    [InlineData("thumbnail-renderer/../thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll", true)]
    [InlineData("/srv/app/thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll", true)]
    [InlineData("../MatricDasbhoard.ThumbnailRenderer.dll", false)]
    [InlineData("/usr/bin/MatricDasbhoard.ThumbnailRenderer.dll", false)]
    [InlineData("/srv/application/x.dll", false)]
    [InlineData("thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer", false)]
    [InlineData("/bin/sh", false)]
    public void Options_RendererPathMustBeDllUnderBaseDirectory(string rendererPath, bool valid)
    {
        var options = new ThumbnailRendererOptions { RendererPath = rendererPath };

        var errors = options.Validate("/srv/app/").ToList();

        Assert.Equal(valid, errors.Count == 0);
    }

    [Fact]
    public void Options_AppsettingsDefaultPassesValidationThroughDataAnnotations()
    {
        var options = new ThumbnailRendererOptions { RendererPath = RealRenderer };
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();

        var valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            options, new System.ComponentModel.DataAnnotations.ValidationContext(options), results, true);

        Assert.True(valid, string.Join("; ", results.Select(r => r.ErrorMessage)));
    }

    [Theory]
    [InlineData("RIFF\u0001\u0000\u0000\u0000WEBPVP8 ", true)]
    [InlineData("RIFF\u0001\u0000\u0000\u0000WAVEfmt ", false)]
    [InlineData("RIFF", false)]
    [InlineData("", false)]
    public void IsWebP_ChecksRiffContainerType(string header, bool expected) =>
        Assert.Equal(expected, ProcessPdfThumbnailRenderer.IsWebP(Encoding.Latin1.GetBytes(header)));

    /// <summary>A stream that cannot seek, like an S3 response body.</summary>
    private sealed class NonSeekableStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }

    /// <summary>A non-seekable stream whose reads fail, like a dropped network connection.</summary>
    private sealed class FailingStream() : MemoryStream([])
    {
        public override bool CanSeek => false;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("connection reset"));
    }

    /// <summary>A seekable stream that claims to be larger than the upload limit.</summary>
    private sealed class OversizedStream : MemoryStream
    {
        public bool WasRead { get; private set; }

        public override long Length => PastPaperUploadRules.MaxFileSizeBytes + 1;

        public override int Read(byte[] buffer, int offset, int count)
        {
            WasRead = true;
            return 0;
        }

        public override int Read(Span<byte> buffer)
        {
            WasRead = true;
            return 0;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            WasRead = true;
            return ValueTask.FromResult(0);
        }
    }
}
