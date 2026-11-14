using System.Buffers;
using System.Globalization;
using System.Text;
using MatricDasbhoard.Application.Features.PastPapers.Enums;

namespace MatricDasbhoard.Application.Features.PastPapers.Parsing;

/// <summary>
/// Pure rules shared by the upload request validator and the upload service: size and format limits,
/// filename sanitising, and the storage layout that <see cref="PastPaperKeyParser"/> recognises.
/// </summary>
public static class PastPaperUploadRules
{
    /// <summary>The maximum accepted PDF size in bytes (50 MB).</summary>
    public const long MaxFileSizeBytes = 50L * 1024 * 1024;

    /// <summary>
    /// The maximum multipart request size in bytes: the file limit plus 1 MB for the other form fields
    /// and multipart framing.
    /// </summary>
    public const long MaxRequestSizeBytes = MaxFileSizeBytes + (1L * 1024 * 1024);

    /// <summary>The maximum length of the display filename (without extension) after sanitising.</summary>
    public const int MaxFileNameLength = 150;

    /// <summary>The earliest accepted examination year.</summary>
    public const int MinYear = 2000;

    /// <summary>The only accepted file extension, including the leading dot.</summary>
    public const string FileExtension = ".pdf";

    /// <summary>The content type stored with every uploaded paper.</summary>
    public const string ContentType = "application/pdf";

    /// <summary>The number of leading bytes inspected by <see cref="HasPdfSignature"/>.</summary>
    public const int SignatureLength = 5;

    /// <summary>
    /// Characters removed from filenames: path separators, characters reserved on common filesystems,
    /// and characters that are awkward in object keys and URLs (including <c>+</c>, which some S3 clients
    /// decode as a space). <c>&amp;</c> is kept because published variant names use it.
    /// </summary>
    private static readonly SearchValues<char> ReservedCharacters =
        SearchValues.Create("\"\\/:*?<>|;#%{}^~[]`+");

    /// <summary>
    /// Returns the latest accepted examination year: next year, so papers for an upcoming sitting can be
    /// staged ahead of time.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>The maximum accepted year.</returns>
    public static int MaxYear(DateTimeOffset now) => now.UtcDateTime.Year + 1;

    /// <summary>
    /// Determines whether the content starts with the PDF signature <c>%PDF-</c>. The client supplied
    /// content type is never trusted.
    /// </summary>
    /// <param name="content">The file content, or at least its first <see cref="SignatureLength"/> bytes.</param>
    /// <returns><c>true</c> when the content starts with the PDF signature.</returns>
    public static bool HasPdfSignature(ReadOnlySpan<byte> content) => content.StartsWith("%PDF-"u8);

    /// <summary>
    /// Determines whether the uploaded filename has the <c>.pdf</c> extension (case-insensitive).
    /// </summary>
    /// <param name="uploadedFileName">The client supplied filename.</param>
    /// <returns><c>true</c> when the extension is <c>.pdf</c>.</returns>
    public static bool HasPdfExtension(string uploadedFileName) =>
        uploadedFileName.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves the sanitised display filename for an upload: the explicit name when one is given,
    /// otherwise the uploaded file's name without directory components or extension.
    /// </summary>
    /// <param name="explicitFileName">The optional display name supplied with the upload.</param>
    /// <param name="uploadedFileName">The client supplied filename of the uploaded file.</param>
    /// <returns>The sanitised name, or an empty string when nothing valid remains.</returns>
    public static string ResolveFileName(string? explicitFileName, string uploadedFileName)
    {
        if (!string.IsNullOrWhiteSpace(explicitFileName))
        {
            return SanitizeFileName(explicitFileName);
        }

        // Some browsers send a full client path (e.g. "C:\fakepath\paper.pdf"): keep the last segment.
        var lastSeparator = uploadedFileName.AsSpan().LastIndexOfAny('/', '\\');
        return SanitizeFileName(lastSeparator >= 0 ? uploadedFileName[(lastSeparator + 1)..] : uploadedFileName);
    }

    /// <summary>
    /// Sanitises a display filename: removes a trailing <c>.pdf</c> extension, path separators, control
    /// and invisible format characters (such as U+202E RIGHT-TO-LEFT OVERRIDE), unpaired surrogates,
    /// private use and unassigned code points, and reserved characters; collapses all whitespace to single
    /// spaces; trims leading and trailing dots, dashes, and spaces; and truncates to
    /// <see cref="MaxFileNameLength"/>.
    /// </summary>
    /// <param name="fileName">The raw filename.</param>
    /// <returns>The sanitised name, or an empty string when nothing valid remains.</returns>
    public static string SanitizeFileName(string fileName)
    {
        var name = HasPdfExtension(fileName) ? fileName[..^FileExtension.Length] : fileName;

        var builder = new StringBuilder(name.Length);
        var previousWasSpace = false;

        // Enumerating runes maps unpaired surrogates to U+FFFD, which IsDisallowed rejects.
        foreach (var rune in name.EnumerateRunes())
        {
            // Any whitespace (including tabs, newlines, and line separators) becomes a single space.
            var isSpace = Rune.IsWhiteSpace(rune);
            if (!isSpace && IsDisallowed(rune))
            {
                continue;
            }

            if (isSpace && previousWasSpace)
            {
                continue;
            }

            if (isSpace)
            {
                builder.Append(' ');
            }
            else
            {
                builder.Append(rune.ToString());
            }

            previousWasSpace = isSpace;
        }

        // Normalising after filtering: string.Normalize throws on unpaired surrogates.
        var sanitized = TrimEdges(builder.ToString().Normalize(NormalizationForm.FormC));
        if (sanitized.Length <= MaxFileNameLength)
        {
            return sanitized;
        }

        var cut = MaxFileNameLength;
        if (char.IsHighSurrogate(sanitized[cut - 1]))
        {
            cut--;
        }

        return TrimEdges(sanitized[..cut]);
    }

    /// <summary>
    /// Builds a session folder name that <see cref="PastPaperKeyParser.ParseFolderSession"/> maps back to
    /// <paramref name="session"/>.
    /// </summary>
    /// <param name="year">The examination year.</param>
    /// <param name="session">The examination sitting.</param>
    /// <returns>The session folder, e.g. <c>2025 November NSC Examination Papers</c>.</returns>
    public static string SessionFolder(int year, PastPaperSession session) => session switch
    {
        PastPaperSession.November => $"{year} November NSC Examination Papers",
        PastPaperSession.MayJune => $"{year} May_June NSC_SC Examination Papers",
        PastPaperSession.FebMarch => $"{year} Feb_March NSC_SC Examination Papers",
        PastPaperSession.Exemplar => $"{year} NSC Exemplar Papers",
        PastPaperSession.CommonPaper => $"{year} Common Paper Examination Papers",
        _ => throw new ArgumentOutOfRangeException(nameof(session), session, "Unknown past paper session.")
    };

    /// <summary>
    /// Builds the session and year marker appended to a title that does not already identify its
    /// sitting, so the parser derives the right year and session from the filename.
    /// </summary>
    /// <param name="year">The examination year.</param>
    /// <param name="session">The examination sitting.</param>
    /// <returns>The marker, e.g. <c>Nov 2025</c> or <c>May-June 2025</c>.</returns>
    public static string SessionMarker(int year, PastPaperSession session) => session switch
    {
        PastPaperSession.November => $"Nov {year}",
        PastPaperSession.MayJune => $"May-June {year}",
        PastPaperSession.FebMarch => $"Feb-March {year}",
        PastPaperSession.Exemplar => $"Exemplar {year}",
        PastPaperSession.CommonPaper => $"Common Paper {year}",
        _ => throw new ArgumentOutOfRangeException(nameof(session), session, "Unknown past paper session.")
    };

    /// <summary>
    /// Builds the storage key for an uploaded PDF.
    /// </summary>
    /// <param name="subject">The canonical subject name (used as the subject folder).</param>
    /// <param name="year">The examination year.</param>
    /// <param name="session">The examination sitting.</param>
    /// <param name="title">The sanitised title, without extension.</param>
    /// <returns>The key, e.g. <c>exam_papers/2025 November NSC Examination Papers/Mathematics/Mathematics P1 Nov 2025.pdf</c>.</returns>
    public static string BuildKey(string subject, int year, PastPaperSession session, string title) =>
        $"{PastPaperKeyParser.KeyPrefix}{SessionFolder(year, session)}/{subject}/{title}{FileExtension}";

    private static bool IsDisallowed(Rune rune)
    {
        if (rune == Rune.ReplacementChar || Rune.IsControl(rune)
            || (rune.IsBmp && ReservedCharacters.Contains((char)rune.Value)))
        {
            return true;
        }

        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.PrivateUse
            or UnicodeCategory.OtherNotAssigned;
    }

    private static string TrimEdges(string value) => value.Trim().Trim('.', '-', ' ');
}
