using System.ComponentModel.DataAnnotations;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Options;

/// <summary>
/// Configuration for the isolated thumbnail renderer child process.
/// Maps to the "ThumbnailRenderer" section in appsettings.json.
/// </summary>
public sealed class ThumbnailRendererOptions : IValidatableObject
{
    public const string SectionName = "ThumbnailRenderer";

    /// <summary>
    /// Gets or sets the path to the renderer <c>.dll</c>, launched through the <c>dotnet</c> host. It must
    /// resolve (relative paths against the API's base directory) to a location under that directory, so
    /// configuration can never point the API at an arbitrary executable. The build and publish steps place the
    /// renderer at <c>thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll</c>.
    /// </summary>
    [Required]
    public string RendererPath { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets the hard limit, in seconds, for one render. On expiry the whole process tree is killed and
    /// the document is treated as permanently unrenderable.
    /// </summary>
    [Range(1, 300)]
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// Gets or sets the managed heap hard limit, in megabytes, passed to the child as
    /// <c>DOTNET_GCHeapHardLimit</c>. PDFium's native allocations are not covered; the child also volunteers
    /// for the OOM killer.
    /// </summary>
    [Range(32, 4096)]
    public int HeapLimitMb { get; init; } = 256;

    /// <summary>
    /// Gets or sets the directory for the spooled PDF and the rendered image. Empty means the system temp
    /// directory (<c>/tmp</c> in containers), which must be writable.
    /// </summary>
    public string TempDirectory { get; init; } = string.Empty;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        Validate(AppContext.BaseDirectory);

    /// <summary>
    /// Checks that <see cref="RendererPath"/> resolves to a <c>.dll</c> under <paramref name="baseDirectory"/>.
    /// </summary>
    /// <param name="baseDirectory">The directory the renderer must sit under (the API's base directory).</param>
    /// <returns>The validation failures, if any.</returns>
    internal IEnumerable<ValidationResult> Validate(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(RendererPath))
        {
            yield break; // Reported by [Required].
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory)) + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(RendererPath, root);
        if (!resolved.StartsWith(root, StringComparison.Ordinal)
            || !resolved.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                "RendererPath must be a .dll under the application's base directory.", [nameof(RendererPath)]);
        }
    }
}
