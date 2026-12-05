using System.Text;
using MatricDasbhoard.Component.Tests.Fixtures;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Options;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>
/// Runs the real child process in <c>--extract-text</c> mode (copied next to the tests by
/// ThumbnailRenderer.targets) and shell-script stand-ins. Process hardening (timeouts, kill tree, exit code
/// mapping) is shared with thumbnails through <see cref="PdfChildProcessRunner"/> and covered in depth by
/// <see cref="ProcessPdfThumbnailRendererTests"/>.
/// </summary>
public sealed class ProcessPdfTextExtractorTests : IDisposable
{
    private const string RealRenderer = "thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll";

    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "text-extractor-tests-" + Guid.NewGuid().ToString("N"));

    private readonly string _scriptRoot;

    public ProcessPdfTextExtractorTests()
    {
        _scriptRoot = Directory.CreateDirectory(_tempRoot + "-scripts").FullName;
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

    private ProcessPdfTextExtractor Create(string rendererPath = RealRenderer, int timeoutSeconds = 30) =>
        new(Options.Create(new ThumbnailRendererOptions
        {
            RendererPath = rendererPath,
            TimeoutSeconds = timeoutSeconds,
            HeapLimitMb = 256,
            TempDirectory = _tempRoot
        }), NullLogger<ProcessPdfTextExtractor>.Instance);

    private void AssertTempFilesDeleted() =>
        Assert.Empty(Directory.Exists(_tempRoot) ? Directory.GetFiles(_tempRoot) : []);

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

    [Fact]
    public async Task Extract_TextPdf_ReturnsTextPerPage()
    {
        using var pdf = new MemoryStream(MinimalPdf.WithText("Photosynthesis converts light energy", "Newton second law"));

        var result = await Create().ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal([1, 2], result.Value.Select(p => p.PageNumber));
        Assert.Contains("Photosynthesis converts light energy", result.Value[0].Text, StringComparison.Ordinal);
        Assert.Contains("Newton second law", result.Value[1].Text, StringComparison.Ordinal);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Extract_PdfWithoutText_ReturnsEmptyPages()
    {
        using var pdf = new MemoryStream(MinimalPdf.Create(pageCount: 2));

        var result = await Create().ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(2, result.Value.Count);
        Assert.All(result.Value, page => Assert.True(string.IsNullOrWhiteSpace(page.Text)));
    }

    [Fact]
    public async Task Extract_CorruptPdf_ReturnsPermanentFailure()
    {
        using var pdf = new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.7\nthis is not a real document\n%%EOF"));

        var result = await Create().ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.TextExtractionFailed, result.Error);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Extract_ExtractorMissing_ReturnsTransientFailure()
    {
        using var pdf = new MemoryStream(MinimalPdf.WithText("hello"));

        var result = await Create(Path.Combine(_scriptRoot, "missing", "Renderer.dll"))
            .ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.TextExtractionUnavailable, result.Error);
    }

    [Fact]
    public async Task Extract_PassesModeFlagBeforePaths()
    {
        // $1 must be the flag, $2 the input, $3 the output; anything else exits with the transient code.
        var script = WriteScript("args.sh",
            "[ \"$1\" = \"--extract-text\" ] && [ -f \"$2\" ] || exit 3\nprintf '[{\"page\":1,\"text\":\"ok\"}]' > \"$3\"");
        using var pdf = new MemoryStream(MinimalPdf.WithText("hello"));

        var result = await Create(script).ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("ok", Assert.Single(result.Value).Text);
        AssertTempFilesDeleted();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"page\":1}")]
    [InlineData("[{\"page\":2,\"text\":\"a\"},{\"page\":1,\"text\":\"b\"}]")]
    [InlineData("[{\"page\":0,\"text\":\"a\"}]")]
    [InlineData("[{\"page\":1}]")]
    public async Task Extract_MalformedOutputAfterCleanExit_ReturnsPermanentFailure(string output)
    {
        var outputFile = Path.Combine(_scriptRoot, "output.txt");
        await File.WriteAllTextAsync(outputFile, output);
        var script = WriteScript("bad-output.sh", $"cp '{outputFile}' \"$3\"");
        using var pdf = new MemoryStream(MinimalPdf.WithText("hello"));

        var result = await Create(script).ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
        AssertTempFilesDeleted();
    }

    [Fact]
    public async Task Extract_InvalidPdfExitCode_ReturnsPermanentFailure()
    {
        var script = WriteScript("invalid.sh", "exit 2");
        using var pdf = new MemoryStream(MinimalPdf.WithText("hello"));

        var result = await Create(script).ExtractPagesAsync(pdf, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.ErrorType);
    }
}
