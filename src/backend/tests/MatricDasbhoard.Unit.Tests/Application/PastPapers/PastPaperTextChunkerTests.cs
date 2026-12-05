using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Search;

namespace MatricDasbhoard.Unit.Tests.Application.PastPapers;

public class PastPaperTextChunkerTests
{
    private const string Sentence = "Photosynthesis converts light energy into chemical energy stored in glucose. ";

    [Fact]
    public void Normalize_CollapsesWhitespaceAndControlCharacters()
    {
        Assert.Equal("Question 1.1 Name the organelle", PastPaperTextChunker.Normalize("  Question\t1.1\r\n\n Name\u0007the   organelle \n"));
    }

    [Theory]
    [InlineData("Answer: ____________ marks", "Answer: marks")]
    [InlineData("Foreword ...................... 2", "Foreword 2")]
    [InlineData("Total ======== 150", "Total 150")]
    [InlineData("a ... b", "a ... b")]
    public void Normalize_DropsAnswerLinesAndDotLeaders(string raw, string expected)
    {
        Assert.Equal(expected, PastPaperTextChunker.Normalize(raw));
    }

    [Fact]
    public void Normalize_RemovesHighlightMarkersFromSourceText()
    {
        var normalized = PastPaperTextChunker.Normalize("x << y >> z");

        Assert.DoesNotContain(PastPaperTextChunker.HighlightStart, normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(PastPaperTextChunker.HighlightEnd, normalized, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<<<<<")]
    [InlineData(">>>>>")]
    [InlineData("a <<< b >>> c")]
    [InlineData("<<<<>>>><<>>")]
    [InlineData("x < < y")]
    public void Normalize_OddAndLongAngleRuns_NeverLeaveHighlightMarkers(string raw)
    {
        var normalized = PastPaperTextChunker.Normalize(raw);

        Assert.DoesNotContain(PastPaperTextChunker.HighlightStart, normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(PastPaperTextChunker.HighlightEnd, normalized, StringComparison.Ordinal);
    }

    [Fact]
    public void Normalize_Empty_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, PastPaperTextChunker.Normalize(string.Empty));
    }

    [Theory]
    [InlineData("KEEP THIS PAGE BLANK")]
    [InlineData("Copyright reserved Please turn over")]
    [InlineData("Kopiereg voorbehou Blaai om asseblief")]
    [InlineData("This page is intentionally left blank.")]
    [InlineData("12")]
    [InlineData("")]
    public void Chunk_SkipsNearEmptyAndBoilerplatePages(string text)
    {
        Assert.Empty(PastPaperTextChunker.Chunk([new PdfPageText(1, text)]));
    }

    [Fact]
    public void Chunk_RemovesBoilerplateFromContent()
    {
        var chunk = Assert.Single(PastPaperTextChunker.Chunk([new PdfPageText(3, Sentence + "Copyright reserved   Please turn over")]));

        Assert.Equal(Sentence.Trim(), chunk.Content);
        Assert.Equal(3, chunk.PageNumber);
        Assert.Equal(0, chunk.ChunkIndex);
    }

    [Fact]
    public void Chunk_LongPage_SplitsWithOverlapWithinLimitAndKeepsPage()
    {
        var text = string.Concat(Enumerable.Repeat(Sentence, 60)); // about 4700 characters

        var chunks = PastPaperTextChunker.Chunk([new PdfPageText(5, text)]);

        Assert.True(chunks.Count >= 4, $"expected at least 4 chunks, got {chunks.Count}");
        Assert.All(chunks, c =>
        {
            Assert.Equal(5, c.PageNumber);
            Assert.InRange(c.Content.Length, 1, PastPaperTextChunker.MaxChunkChars);
            Assert.False(c.Content.StartsWith(' '));
        });
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.ChunkIndex));

        // Consecutive chunks share text, so a phrase cut at a boundary is still searchable in one chunk.
        for (var i = 1; i < chunks.Count; i++)
        {
            var tail = chunks[i - 1].Content[^60..];
            Assert.Contains(tail[tail.IndexOf(' ')..].Trim(), chunks[i].Content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Chunk_WordsLongerThanChunk_StillTerminates()
    {
        var text = new string('x', PastPaperTextChunker.MaxChunkChars * 3);

        var chunks = PastPaperTextChunker.Chunk([new PdfPageText(1, text)]);

        Assert.InRange(chunks.Count, 3, 4);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= PastPaperTextChunker.MaxChunkChars));
    }

    [Fact]
    public void Chunk_MultiplePages_NumbersChunksAcrossDocumentInPageOrder()
    {
        var chunks = PastPaperTextChunker.Chunk(
        [
            new PdfPageText(2, "Second page " + Sentence),
            new PdfPageText(1, "KEEP THIS PAGE BLANK"),
            new PdfPageText(3, "Third page " + Sentence)
        ]);

        Assert.Equal([2, 3], chunks.Select(c => c.PageNumber));
        Assert.Equal([0, 1], chunks.Select(c => c.ChunkIndex));
    }
}
