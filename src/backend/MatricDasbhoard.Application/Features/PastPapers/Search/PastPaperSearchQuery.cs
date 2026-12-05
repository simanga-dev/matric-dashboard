namespace MatricDasbhoard.Application.Features.PastPapers.Search;

/// <summary>
/// Decides how a free-text query is run against the past paper text index.
/// </summary>
public static class PastPaperSearchQuery
{
    /// <summary>The shortest accepted query, in characters after trimming.</summary>
    public const int MinLength = 2;

    /// <summary>The longest accepted query, in characters.</summary>
    public const int MaxLength = 200;

    /// <summary>
    /// Returns whether to retry a query in "any term" mode after the strict "all terms" run found nothing.
    /// Natural-language questions rarely have every word in one chunk, so they fall back; a single-term query
    /// (where both modes are the same) and a query with an explicit quoted phrase (the user asked for exact
    /// wording) do not.
    /// </summary>
    /// <param name="strictMatchCount">How many chunks the strict run matched.</param>
    /// <param name="query">The user's query.</param>
    /// <returns><c>true</c> to run the fallback.</returns>
    public static bool ShouldFallback(int strictMatchCount, string query) =>
        strictMatchCount == 0 && !query.Contains('"') && CountTerms(query) >= 2;

    /// <summary>
    /// Counts runs of letters or digits in <paramref name="query"/>.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <returns>The number of terms.</returns>
    public static int CountTerms(string query)
    {
        var count = 0;
        var inTerm = false;
        foreach (var c in query)
        {
            var isTermChar = char.IsLetterOrDigit(c);
            if (isTermChar && !inTerm)
            {
                count++;
            }

            inTerm = isTermChar;
        }

        return count;
    }
}
