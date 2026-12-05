using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Search;

namespace MatricDasbhoard.Unit.Tests.Application.PastPapers;

public class PastPaperSearchQueryTests
{
    [Theory]
    [InlineData(0, "what is the formula for kinetic energy", true)]
    [InlineData(0, "kinetic energy", true)]
    [InlineData(3, "kinetic energy", false)]
    [InlineData(0, "photosynthesis", false)]
    [InlineData(0, "\"kinetic energy\" formula", false)]
    [InlineData(0, "  ", false)]
    public void ShouldFallback_OnlyForMultiTermQueriesWithoutStrictHits(int strictHits, string query, bool expected)
    {
        Assert.Equal(expected, PastPaperSearchQuery.ShouldFallback(strictHits, query));
    }

    [Theory]
    [InlineData("  kinetic energy  ", "kinetic energy")]
    [InlineData("a b c d e f g h i j k l", "a b c d e f g h i j k l")]
    [InlineData("a b c d e f g h i j k l m n o", "a b c d e f g h i j k l")]
    [InlineData("\"a b\" c-d e f g h i j k l -m", "\"a b\" c-d e f g h i j k l -")]
    public void LimitTerms_KeepsAtMostTwelveTerms(string query, string expected)
    {
        var limited = PastPaperSearchQuery.LimitTerms(query);

        Assert.Equal(expected, limited);
        Assert.True(PastPaperSearchQuery.CountTerms(limited) <= PastPaperSearchQuery.MaxTerms);
    }

    [Fact]
    public void LimitTerms_LongQuestion_IsCut()
    {
        var question = string.Join(' ', Enumerable.Range(1, 100).Select(i => $"word{i}"));

        Assert.Equal(PastPaperSearchQuery.MaxTerms, PastPaperSearchQuery.CountTerms(PastPaperSearchQuery.LimitTerms(question)));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("F = ma, Newton's 2nd law", 6)]
    [InlineData("--- !!!", 0)]
    public void CountTerms_CountsLetterOrDigitRuns(string query, int expected)
    {
        Assert.Equal(expected, PastPaperSearchQuery.CountTerms(query));
    }
}

public class PastPaperFilterInputTests
{
    private static PastPaperOutput Paper(PastPaperLanguage? language = PastPaperLanguage.English) => new(
        "0123456789abcdef0123456789abcdef", "Mathematics P1", "Mathematics", 2024, PastPaperSession.November, 12, 1,
        PastPaperKind.QuestionPaper, language, null, "pdf", 1, null);

    [Fact]
    public void Matches_NoFilters_MatchesEverything()
    {
        Assert.True(new PastPaperFilterInput().Matches(Paper()));
    }

    [Fact]
    public void IsEmpty_OnlyWhenNoFilterIsSet()
    {
        Assert.True(new PastPaperFilterInput().IsEmpty);
        Assert.True(new PastPaperFilterInput(Subject: "  ").IsEmpty);
        Assert.False(new PastPaperFilterInput(Kind: PastPaperKind.Memo).IsEmpty);
        Assert.False(new PastPaperFilterInput(Subject: "Mathematics").IsEmpty);
    }

    [Fact]
    public void Matches_AllFieldsMatching_ReturnsTrue()
    {
        var filter = new PastPaperFilterInput(" mathematics ", 2024, PastPaperSession.November, 12,
            PastPaperLanguage.English, 1, PastPaperKind.QuestionPaper);

        Assert.True(filter.Matches(Paper()));
    }

    [Theory]
    [InlineData("Physical Sciences", null, null)]
    [InlineData(null, 2023, null)]
    [InlineData(null, null, 2)]
    public void Matches_AnyFieldDiffering_ReturnsFalse(string? subject, int? year, int? paperNumber)
    {
        Assert.False(new PastPaperFilterInput(subject, year, PaperNumber: paperNumber).Matches(Paper()));
    }

    [Fact]
    public void Matches_Language_SingleLanguageAlsoMatchesBilingual()
    {
        var english = new PastPaperFilterInput(Language: PastPaperLanguage.English);
        var bilingual = new PastPaperFilterInput(Language: PastPaperLanguage.EnglishAndAfrikaans);

        Assert.True(english.Matches(Paper(PastPaperLanguage.EnglishAndAfrikaans)));
        Assert.False(english.Matches(Paper(PastPaperLanguage.Afrikaans)));
        Assert.False(bilingual.Matches(Paper(PastPaperLanguage.English)));
    }
}
