using MatricDasbhoard.Application.Features.PastPapers.Parsing;

namespace MatricDasbhoard.Unit.Tests.Application.PastPapers;

/// <summary>Thumbnail and failure marker key layout, and job argument key validation.</summary>
public class PastPaperThumbnailRulesTests
{
    private const string Key = "exam_papers/2025 November NSC Examination Papers/Mathematics/Maths P1 Nov 2025.pdf";

    [Fact]
    public void KeyFor_PrefixesThumbnailsAndAppendsWebP() =>
        Assert.Equal("thumbnails/" + Key + ".webp", PastPaperThumbnailRules.KeyFor(Key));

    [Fact]
    public void FailureMarkerKeyFor_SitsNextToTheThumbnail() =>
        Assert.Equal("thumbnails/" + Key + ".failed", PastPaperThumbnailRules.FailureMarkerKeyFor(Key));

    [Theory]
    [InlineData(Key, true)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/Answer Book.docx", true)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/a..b.pdf", false)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/../Mathematics/x.pdf", false)]
    [InlineData("exam_papers/2025 November NSC Examination Papers//Mathematics/x.pdf", false)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics\\x.pdf", false)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/x\t.pdf", false)]
    [InlineData("exam_papers/2025 November NSC Examination Papers/Mathematics/x\u007f.pdf", false)]
    [InlineData("avatars/user.pdf", false)]
    [InlineData("exam_papers/x.pdf", false)]
    [InlineData("", false)]
    public void IsValidPaperKey_RequiresParseableKeyWithoutTraversalOrControlCharacters(string key, bool expected) =>
        Assert.Equal(expected, PastPaperThumbnailRules.IsValidPaperKey(key));

    [Theory]
    [InlineData("a/b.pdf", true)]
    [InlineData("a/b.PDF", true)]
    [InlineData("a/b.docx", false)]
    [InlineData("a/pdf", false)]
    public void IsPdfKey_ChecksExtensionCaseInsensitively(string key, bool expected) =>
        Assert.Equal(expected, PastPaperThumbnailRules.IsPdfKey(key));
}
