using MatricDasbhoard.Application.Features.PastPapers.Enums;

namespace MatricDasbhoard.Application.Features.PastPapers.Dtos;

/// <summary>
/// Optional catalog metadata filters shared by the listing, content search, and question answering.
/// </summary>
/// <param name="Subject">Optional exact subject name (case-insensitive).</param>
/// <param name="Year">Optional year.</param>
/// <param name="Session">Optional examination sitting.</param>
/// <param name="Grade">Optional grade.</param>
/// <param name="Language">Optional language. English and Afrikaans also match bilingual papers.</param>
/// <param name="PaperNumber">Optional paper number.</param>
/// <param name="Kind">Optional document kind.</param>
public sealed record PastPaperFilterInput(
    string? Subject = null,
    int? Year = null,
    PastPaperSession? Session = null,
    int? Grade = null,
    PastPaperLanguage? Language = null,
    int? PaperNumber = null,
    PastPaperKind? Kind = null)
{
    /// <summary>
    /// Gets whether no filter is set, so every paper matches.
    /// </summary>
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Subject) && Year is null && Session is null && Grade is null && Language is null
        && PaperNumber is null && Kind is null;

    /// <summary>
    /// Returns whether <paramref name="paper"/> satisfies every filter that is set.
    /// </summary>
    /// <param name="paper">The paper to test.</param>
    /// <returns><c>true</c> when the paper matches.</returns>
    public bool Matches(PastPaperOutput paper)
    {
        if (!string.IsNullOrWhiteSpace(Subject)
            && !string.Equals(paper.Subject, Subject.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Language is { } language)
        {
            var matchesLanguage = language == PastPaperLanguage.EnglishAndAfrikaans
                ? paper.Language == PastPaperLanguage.EnglishAndAfrikaans
                : paper.Language == language || paper.Language == PastPaperLanguage.EnglishAndAfrikaans;
            if (!matchesLanguage)
            {
                return false;
            }
        }

        return (Year is null || paper.Year == Year)
            && (Session is null || paper.Session == Session)
            && (Grade is null || paper.Grade == Grade)
            && (PaperNumber is null || paper.PaperNumber == PaperNumber)
            && (Kind is null || paper.Kind == Kind);
    }
}
