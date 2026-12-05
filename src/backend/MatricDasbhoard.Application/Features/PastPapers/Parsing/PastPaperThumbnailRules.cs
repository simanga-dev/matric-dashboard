namespace MatricDasbhoard.Application.Features.PastPapers.Parsing;

/// <summary>
/// Storage layout and image limits for past paper thumbnails. Thumbnails live outside the catalog prefix at
/// <c>thumbnails/{paper key}.webp</c>, so they never appear in the catalog listing.
/// </summary>
public static class PastPaperThumbnailRules
{
    /// <summary>The key prefix under which all thumbnails are stored.</summary>
    public const string KeyPrefix = "thumbnails/";

    /// <summary>The suffix appended to the paper key to form the thumbnail key.</summary>
    public const string KeySuffix = ".webp";

    /// <summary>
    /// The suffix appended to the paper key to form the failure marker key. A marker records that the PDF could
    /// not be rendered, so the backfill does not retry it every day.
    /// </summary>
    public const string FailureMarkerSuffix = ".failed";

    /// <summary>The MIME type of failure markers.</summary>
    public const string FailureMarkerContentType = "application/json";

    /// <summary>The MIME type of stored thumbnails.</summary>
    public const string ContentType = "image/webp";

    /// <summary>The maximum length, in pixels, of the longest side of a thumbnail.</summary>
    public const int MaxDimension = 480;

    /// <summary>
    /// Returns the thumbnail object key for the paper stored at <paramref name="paperKey"/>.
    /// </summary>
    /// <param name="paperKey">The object key of the paper.</param>
    /// <returns>The thumbnail object key.</returns>
    public static string KeyFor(string paperKey) => KeyPrefix + paperKey + KeySuffix;

    /// <summary>
    /// Returns the failure marker object key for the paper stored at <paramref name="paperKey"/>.
    /// </summary>
    /// <param name="paperKey">The object key of the paper.</param>
    /// <returns>The failure marker object key.</returns>
    public static string FailureMarkerKeyFor(string paperKey) => KeyPrefix + paperKey + FailureMarkerSuffix;

    /// <summary>
    /// Returns whether <paramref name="paperKey"/> is safe to act on in a background job: it must parse as a
    /// catalog key and must not contain <c>..</c>, a backslash, an empty path segment (<c>//</c>), or control
    /// characters. Job arguments are persisted, so they are re-validated rather than trusted.
    /// </summary>
    /// <param name="paperKey">The object key of the paper.</param>
    /// <returns><c>true</c> when the key is a well-formed catalog key.</returns>
    public static bool IsValidPaperKey(string paperKey) =>
        !string.IsNullOrEmpty(paperKey)
        && !paperKey.Contains("..", StringComparison.Ordinal)
        && !paperKey.Contains('\\')
        && !paperKey.Contains("//", StringComparison.Ordinal)
        && !paperKey.Any(char.IsControl)
        && PastPaperKeyParser.Parse(paperKey, 0) is not null;

    /// <summary>
    /// Returns whether <paramref name="paperKey"/> names a PDF (case-insensitive <c>.pdf</c> extension),
    /// the only file type a thumbnail can be rendered from.
    /// </summary>
    /// <param name="paperKey">The object key of the paper.</param>
    /// <returns><c>true</c> when the key ends in <c>.pdf</c>.</returns>
    public static bool IsPdfKey(string paperKey) =>
        paperKey.EndsWith(PastPaperUploadRules.FileExtension, StringComparison.OrdinalIgnoreCase);
}
