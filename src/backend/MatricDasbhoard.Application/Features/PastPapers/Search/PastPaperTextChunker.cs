using System.Text;
using System.Text.RegularExpressions;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;

namespace MatricDasbhoard.Application.Features.PastPapers.Search;

/// <summary>
/// Turns extracted PDF page text into normalised, searchable chunks: whitespace is collapsed, answer lines and
/// dot leaders are dropped, recurring exam boilerplate ("Copyright reserved", "Please turn over") is removed,
/// near-empty pages are skipped, and long pages are split into overlapping chunks that keep their page number.
/// </summary>
public static partial class PastPaperTextChunker
{
    /// <summary>The target maximum length of a chunk, in characters.</summary>
    public const int MaxChunkChars = 1500;

    /// <summary>How many characters consecutive chunks of the same page share.</summary>
    public const int OverlapChars = 150;

    /// <summary>
    /// The fewest letters a page must keep after boilerplate removal to be indexed. Pages below this are blank,
    /// "keep this page blank", or copyright-only.
    /// </summary>
    public const int MinPageLetters = 40;

    /// <summary>
    /// Marks the start of a matched word in search snippets. Chunk text never contains it (see
    /// <see cref="Normalize"/>), so clients can split on it safely. Snippets are plain text, never HTML.
    /// </summary>
    public const string HighlightStart = "<<";

    /// <summary>Marks the end of a matched word in search snippets.</summary>
    public const string HighlightEnd = ">>";

    /// <summary>How far back from the chunk limit a break at whitespace is looked for.</summary>
    private const int BreakSearchWindow = 200;

    /// <summary>
    /// Phrases printed on most NSC pages that carry no content. Removed before indexing (case-insensitive).
    /// </summary>
    private static readonly string[] Boilerplate =
    [
        "copyright reserved",
        "kopiereg voorbehou",
        "please turn over",
        "blaai om asseblief",
        "keep this page blank",
        "this page is intentionally left blank",
        "intentionally left blank",
        "hou hierdie bladsy skoon",
        "blank page"
    ];

    /// <summary>
    /// Collapses whitespace, removes control characters, answer lines and dot leaders (runs of four or more
    /// dots, underscores, dashes, or equals signs), and the snippet highlight markers, then trims.
    /// </summary>
    /// <param name="text">The raw extracted text.</param>
    /// <returns>The normalised text, possibly empty.</returns>
    public static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var cleaned = FillerRunRegex().Replace(text, " ");
        // Collapse whole runs, not pairs: replacing "<<" once would turn "<<<<<" into "<<<".
        cleaned = AngleOpenRunRegex().Replace(cleaned, "<");
        cleaned = AngleCloseRunRegex().Replace(cleaned, ">");

        var builder = new StringBuilder(cleaned.Length);
        var pendingSpace = false;
        foreach (var c in cleaned)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Removes recurring boilerplate phrases from normalised text and re-collapses the spaces they leave.
    /// </summary>
    /// <param name="normalized">Text produced by <see cref="Normalize"/>.</param>
    /// <returns>The text without boilerplate.</returns>
    public static string RemoveBoilerplate(string normalized)
    {
        var result = normalized;
        foreach (var phrase in Boilerplate)
        {
            result = result.Replace(phrase, " ", StringComparison.OrdinalIgnoreCase);
        }

        return Normalize(result);
    }

    /// <summary>
    /// Returns whether a page keeps at least <see cref="MinPageLetters"/> letters, so blank and boilerplate-only
    /// pages are skipped.
    /// </summary>
    /// <param name="content">Text produced by <see cref="RemoveBoilerplate"/>.</param>
    /// <returns><c>true</c> when the page is worth indexing.</returns>
    public static bool IsMeaningful(string content)
    {
        var letters = 0;
        foreach (var c in content)
        {
            if (char.IsLetter(c) && ++letters >= MinPageLetters)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Normalises every page, skips near-empty ones, and splits the rest into chunks of at most
    /// <see cref="MaxChunkChars"/> characters that overlap by about <see cref="OverlapChars"/> and break at
    /// whitespace where possible. Chunk indexes run from zero across the whole document, in page order.
    /// </summary>
    /// <param name="pages">The extracted pages.</param>
    /// <returns>The chunks, in page order.</returns>
    public static IReadOnlyList<PastPaperTextChunk> Chunk(IEnumerable<PdfPageText> pages)
    {
        var chunks = new List<PastPaperTextChunk>();
        foreach (var page in pages.OrderBy(p => p.PageNumber))
        {
            var content = RemoveBoilerplate(Normalize(page.Text));
            if (!IsMeaningful(content))
            {
                continue;
            }

            foreach (var piece in Split(content))
            {
                chunks.Add(new PastPaperTextChunk(page.PageNumber, chunks.Count, piece));
            }
        }

        return chunks;
    }

    /// <summary>
    /// Splits normalised page text into overlapping pieces, each at most <see cref="MaxChunkChars"/> long.
    /// </summary>
    private static IEnumerable<string> Split(string content)
    {
        var start = 0;
        while (start < content.Length)
        {
            var end = Math.Min(start + MaxChunkChars, content.Length);
            if (end < content.Length)
            {
                var space = content.LastIndexOf(' ', end - 1, Math.Min(BreakSearchWindow, end - start));
                if (space > start)
                {
                    end = space;
                }
            }

            var piece = content[start..end].Trim();
            if (piece.Length > 0)
            {
                yield return piece;
            }

            if (end >= content.Length)
            {
                yield break;
            }

            // Step back for the overlap, then forward to a word start so no chunk begins mid-word.
            var next = Math.Max(end - OverlapChars, start + 1);
            var wordStart = content.IndexOf(' ', next, end - next);
            start = wordStart >= 0 ? wordStart + 1 : next;
        }
    }

    [GeneratedRegex(@"[._\-=]{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex FillerRunRegex();

    [GeneratedRegex("<{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex AngleOpenRunRegex();

    [GeneratedRegex(">{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex AngleCloseRunRegex();
}
