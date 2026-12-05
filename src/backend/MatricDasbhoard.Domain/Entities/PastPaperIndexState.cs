using MatricDasbhoard.Domain.Enums;

namespace MatricDasbhoard.Domain.Entities;

/// <summary>
/// Records the text indexing state of one past paper, so a paper is only re-indexed when its stored object
/// changes and a paper whose text cannot be extracted is not retried forever. Removed (not soft-deleted) with
/// its chunks when the paper leaves the catalog.
/// </summary>
public sealed class PastPaperIndexState : BaseEntity
{
    /// <summary>
    /// Gets the opaque identifier of the paper (32 lowercase hex characters). Unique.
    /// </summary>
    public string PaperId { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the object storage key the paper was indexed from. Never exposed to clients.
    /// </summary>
    public string StorageKey { get; private set; } = string.Empty;

    /// <summary>
    /// Gets when the indexed object was last modified in storage (UTC), if storage reported it.
    /// </summary>
    public DateTime? SourceLastModified { get; private set; }

    /// <summary>
    /// Gets the outcome of the last indexing attempt.
    /// </summary>
    public PastPaperIndexStatus Status { get; private set; }

    /// <summary>
    /// Gets when the last indexing attempt finished (UTC), whatever its outcome, including transient failures.
    /// The backfill retries the oldest attempts first.
    /// </summary>
    public DateTime IndexedAt { get; private set; }

    /// <summary>
    /// Gets the number of pages in the document (0 when extraction failed).
    /// </summary>
    public int PageCount { get; private set; }

    /// <summary>
    /// Gets the number of searchable chunks stored for the paper (0 when extraction failed or the document has
    /// no meaningful text).
    /// </summary>
    public int ChunkCount { get; private set; }

    /// <summary>
    /// Required by EF Core.
    /// </summary>
    private PastPaperIndexState()
    {
    }

    /// <summary>
    /// Creates the state for a paper that has not been indexed yet, with status
    /// <see cref="PastPaperIndexStatus.Pending"/>. Call <see cref="MarkIndexed"/>, <see cref="MarkFailed"/>, or
    /// <see cref="MarkAttempted"/> before saving.
    /// </summary>
    /// <param name="paperId">The paper identifier (32 lowercase hex characters).</param>
    /// <param name="storageKey">The object storage key of the paper.</param>
    /// <exception cref="ArgumentException">Thrown when an argument breaks an invariant.</exception>
    public PastPaperIndexState(string paperId, string storageKey)
    {
        EnsurePaperId(paperId);
        EnsureStorageKey(storageKey);

        Id = Guid.NewGuid();
        PaperId = paperId;
        StorageKey = storageKey;
        Status = PastPaperIndexStatus.Pending;
    }

    /// <summary>
    /// Records a successful indexing run.
    /// </summary>
    /// <param name="storageKey">The object storage key that was indexed.</param>
    /// <param name="sourceLastModified">When the object was last modified, if known.</param>
    /// <param name="pageCount">The number of pages in the document.</param>
    /// <param name="chunkCount">The number of chunks stored.</param>
    /// <param name="indexedAt">When indexing finished.</param>
    /// <exception cref="ArgumentException">Thrown when an argument breaks an invariant.</exception>
    public void MarkIndexed(
        string storageKey, DateTime? sourceLastModified, int pageCount, int chunkCount, DateTime indexedAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
        ArgumentOutOfRangeException.ThrowIfNegative(chunkCount);
        Record(storageKey, sourceLastModified, PastPaperIndexStatus.Indexed, indexedAt);
        PageCount = pageCount;
        ChunkCount = chunkCount;
    }

    /// <summary>
    /// Records a permanent extraction failure, so the paper is skipped until its stored object changes.
    /// </summary>
    /// <param name="storageKey">The object storage key that failed.</param>
    /// <param name="sourceLastModified">When the object was last modified, if known.</param>
    /// <param name="failedAt">When the attempt finished.</param>
    /// <exception cref="ArgumentException">Thrown when an argument breaks an invariant.</exception>
    public void MarkFailed(string storageKey, DateTime? sourceLastModified, DateTime failedAt)
    {
        Record(storageKey, sourceLastModified, PastPaperIndexStatus.Failed, failedAt);
        PageCount = 0;
        ChunkCount = 0;
    }

    /// <summary>
    /// Records an attempt that failed transiently. Only the attempt time changes: an indexed paper keeps its
    /// chunks and stays stale (so it is retried), and a never-indexed paper stays
    /// <see cref="PastPaperIndexStatus.Pending"/>.
    /// </summary>
    /// <param name="attemptedAt">When the attempt finished.</param>
    public void MarkAttempted(DateTime attemptedAt) => IndexedAt = attemptedAt.ToUniversalTime();

    /// <summary>
    /// Returns whether this state still describes the stored object: same key and same last-modified time.
    /// A current state (indexed or failed) needs no further work; a pending state is never current.
    /// </summary>
    /// <param name="storageKey">The object storage key.</param>
    /// <param name="sourceLastModified">When the object was last modified, if known.</param>
    /// <returns><c>true</c> when the object has not changed since the last attempt.</returns>
    public bool IsCurrentFor(string storageKey, DateTime? sourceLastModified) =>
        Status != PastPaperIndexStatus.Pending
        && string.Equals(StorageKey, storageKey, StringComparison.Ordinal)
        && Nullable.Equals(SourceLastModified, sourceLastModified?.ToUniversalTime());

    private void Record(string storageKey, DateTime? sourceLastModified, PastPaperIndexStatus status, DateTime at)
    {
        EnsureStorageKey(storageKey);
        StorageKey = storageKey;
        SourceLastModified = sourceLastModified?.ToUniversalTime();
        Status = status;
        IndexedAt = at.ToUniversalTime();
    }

    /// <summary>
    /// Checks that <paramref name="paperId"/> is 32 lowercase hex characters.
    /// </summary>
    internal static void EnsurePaperId(string paperId)
    {
        if (paperId is not { Length: PastPaperChunk.PaperIdLength }
            || !paperId.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            throw new ArgumentException("The paper identifier must be 32 lowercase hex characters.", nameof(paperId));
        }
    }

    /// <summary>
    /// Checks that <paramref name="storageKey"/> is non-empty and within <see cref="PastPaperChunk.MaxStorageKeyLength"/>.
    /// </summary>
    internal static void EnsureStorageKey(string storageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(storageKey.Length, PastPaperChunk.MaxStorageKeyLength);
    }
}
