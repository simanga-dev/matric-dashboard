namespace MatricDasbhoard.Domain.Entities;

/// <summary>
/// A searchable piece of a past paper's extracted text. Long pages are split into several chunks; every chunk
/// keeps the page it came from. Chunks are derived data: they are replaced as a whole whenever the paper is
/// re-indexed and removed (not soft-deleted) when the paper leaves the catalog.
/// </summary>
public sealed class PastPaperChunk : BaseEntity
{
    /// <summary>The exact length of a past paper identifier.</summary>
    public const int PaperIdLength = 32;

    /// <summary>The longest storage key accepted.</summary>
    public const int MaxStorageKeyLength = 1024;

    /// <summary>
    /// Gets the opaque identifier of the paper (32 lowercase hex characters) the chunk belongs to.
    /// </summary>
    public string PaperId { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the object storage key of the paper the text was extracted from. Never exposed to clients.
    /// </summary>
    public string StorageKey { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the one-based page number the text comes from.
    /// </summary>
    public int PageNumber { get; private set; }

    /// <summary>
    /// Gets the zero-based position of the chunk within the paper, unique per paper.
    /// </summary>
    public int ChunkIndex { get; private set; }

    /// <summary>
    /// Gets the normalised chunk text.
    /// </summary>
    public string Content { get; private set; } = string.Empty;

    /// <summary>
    /// Required by EF Core.
    /// </summary>
    private PastPaperChunk()
    {
    }

    /// <summary>
    /// Creates a chunk.
    /// </summary>
    /// <param name="paperId">The paper identifier (32 lowercase hex characters).</param>
    /// <param name="storageKey">The object storage key of the paper.</param>
    /// <param name="pageNumber">The one-based page number.</param>
    /// <param name="chunkIndex">The zero-based chunk position within the paper.</param>
    /// <param name="content">The normalised, non-empty chunk text.</param>
    /// <exception cref="ArgumentException">Thrown when an argument breaks an invariant.</exception>
    public PastPaperChunk(string paperId, string storageKey, int pageNumber, int chunkIndex, string content)
    {
        PastPaperIndexState.EnsurePaperId(paperId);
        PastPaperIndexState.EnsureStorageKey(storageKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(chunkIndex);
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        Id = Guid.NewGuid();
        PaperId = paperId;
        StorageKey = storageKey;
        PageNumber = pageNumber;
        ChunkIndex = chunkIndex;
        Content = content;
    }
}
