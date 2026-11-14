using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;

namespace MatricDasbhoard.Unit.Tests.Application.PastPapers;

/// <summary>Filename sanitising, PDF detection, and the upload storage layout.</summary>
public class PastPaperUploadRulesTests
{
    [Theory]
    [InlineData("Mathematics P1 Nov 2025 Eng", "Mathematics P1 Nov 2025 Eng")]
    [InlineData("  Mathematics   P1\tEng  ", "Mathematics P1 Eng")]
    [InlineData("Mathematics P1.PDF", "Mathematics P1")]
    [InlineData("../../etc/passwd", "etcpasswd")]
    [InlineData("a\\b/c:d*e?f\"g<h>i|j;k#l%m", "abcdefghijklm")]
    [InlineData("Maths\u202Egnp.exe", "Mathsgnp.exe")]
    [InlineData("Maths\u0000P1\u001F", "MathsP1")]
    [InlineData("Maths\u200BP1", "MathsP1")]
    [InlineData("...Maths P1---", "Maths P1")]
    [InlineData("Maths & Afr (Final)", "Maths & Afr (Final)")]
    [InlineData("Maths+P1 C++", "MathsP1 C")]
    [InlineData("Welding & Metalwork", "Welding & Metalwork")]
    public void SanitizeFileName_RemovesUnsafeCharacters(string raw, string expected) =>
        Assert.Equal(expected, PastPaperUploadRules.SanitizeFileName(raw));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".pdf")]
    [InlineData("///\\\\")]
    [InlineData("\u202E\u200B")]
    public void SanitizeFileName_NothingValid_ReturnsEmpty(string raw) =>
        Assert.Equal(string.Empty, PastPaperUploadRules.SanitizeFileName(raw));

    [Fact]
    public void SanitizeFileName_DropsUnpairedSurrogates()
    {
        Assert.Equal("MathsP1", PastPaperUploadRules.SanitizeFileName("Maths\uD800P1"));
    }

    [Fact]
    public void SanitizeFileName_TruncatesToMaxLength()
    {
        var result = PastPaperUploadRules.SanitizeFileName(new string('a', 400));

        Assert.Equal(PastPaperUploadRules.MaxFileNameLength, result.Length);
    }

    [Fact]
    public void SanitizeFileName_TruncationNeverSplitsSurrogatePair()
    {
        var raw = new string('a', PastPaperUploadRules.MaxFileNameLength - 1) + "\U0001F600";

        var result = PastPaperUploadRules.SanitizeFileName(raw);

        Assert.Equal(new string('a', PastPaperUploadRules.MaxFileNameLength - 1), result);
    }

    [Theory]
    [InlineData(null, "C:\\fakepath\\Maths P1.pdf", "Maths P1")]
    [InlineData(null, "folder/Maths P1.pdf", "Maths P1")]
    [InlineData("   ", "Maths P1.pdf", "Maths P1")]
    [InlineData("Custom/Title", "Maths P1.pdf", "CustomTitle")]
    public void ResolveFileName_PrefersExplicitNameAndStripsClientPath(
        string? explicitName, string uploaded, string expected) =>
        Assert.Equal(expected, PastPaperUploadRules.ResolveFileName(explicitName, uploaded));

    [Theory]
    [InlineData("%PDF-1.7\n", true)]
    [InlineData("%PDF-", true)]
    [InlineData("%PDF", false)]
    [InlineData("PK\u0003\u0004", false)]
    [InlineData("", false)]
    public void HasPdfSignature_ChecksMagicBytes(string content, bool expected) =>
        Assert.Equal(expected, PastPaperUploadRules.HasPdfSignature(System.Text.Encoding.ASCII.GetBytes(content)));

    [Theory]
    [InlineData("paper.pdf", true)]
    [InlineData("paper.PDF", true)]
    [InlineData("paper.pdf.exe", false)]
    [InlineData("paper", false)]
    public void HasPdfExtension_RequiresPdfSuffix(string fileName, bool expected) =>
        Assert.Equal(expected, PastPaperUploadRules.HasPdfExtension(fileName));

    [Theory]
    [InlineData(PastPaperSession.November)]
    [InlineData(PastPaperSession.MayJune)]
    [InlineData(PastPaperSession.FebMarch)]
    [InlineData(PastPaperSession.Exemplar)]
    [InlineData(PastPaperSession.CommonPaper)]
    public void SessionFolder_IsRecognisedByParser(PastPaperSession session) =>
        Assert.Equal(session, PastPaperKeyParser.ParseFolderSession(PastPaperUploadRules.SessionFolder(2025, session)));

    [Theory]
    [InlineData(PastPaperSession.November)]
    [InlineData(PastPaperSession.MayJune)]
    [InlineData(PastPaperSession.FebMarch)]
    [InlineData(PastPaperSession.Exemplar)]
    [InlineData(PastPaperSession.CommonPaper)]
    public void BuildKey_WithMarker_RoundTripsThroughParser(PastPaperSession session)
    {
        var title = $"Mathematics P1 {PastPaperUploadRules.SessionMarker(2025, session)}";

        var parsed = PastPaperKeyParser.Parse(PastPaperUploadRules.BuildKey("Mathematics", 2025, session, title), 10);

        Assert.NotNull(parsed);
        Assert.Equal("Mathematics", parsed.Subject);
        Assert.Equal(2025, parsed.Year);
        Assert.Equal(session, parsed.Session);
        Assert.Equal(1, parsed.PaperNumber);
        Assert.Equal("pdf", parsed.FileType);
    }

    public static TheoryData<string, PastPaperSession> EverySubjectAndSession()
    {
        var data = new TheoryData<string, PastPaperSession>();
        foreach (var subject in PastPaperKeyParser.Subjects)
        {
            foreach (var session in Enum.GetValues<PastPaperSession>())
            {
                data.Add(subject, session);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EverySubjectAndSession))]
    public void BuildKey_EverySubjectAndSession_RoundTripsThroughParser(string subject, PastPaperSession session)
    {
        var title = $"{subject} P2 {PastPaperUploadRules.SessionMarker(2024, session)}";

        var parsed = PastPaperKeyParser.Parse(PastPaperUploadRules.BuildKey(subject, 2024, session, title), 10);

        Assert.NotNull(parsed);
        Assert.Equal(subject, parsed.Subject);
        Assert.Equal(2024, parsed.Year);
        Assert.Equal(session, parsed.Session);
    }

    [Fact]
    public void MaxYear_IsNextYear() =>
        Assert.Equal(2027, PastPaperUploadRules.MaxYear(new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Subjects_AreSortedAndIncludeCanonicalNames()
    {
        Assert.Contains("Mathematics", PastPaperKeyParser.Subjects);
        Assert.Contains("Engineering Graphics and Design", PastPaperKeyParser.Subjects);
        Assert.Equal(PastPaperKeyParser.Subjects.Order(StringComparer.Ordinal), PastPaperKeyParser.Subjects);
        Assert.All(PastPaperKeyParser.Subjects, s => Assert.Equal(s, PastPaperKeyParser.CanonicalSubject(s)));
    }
}
