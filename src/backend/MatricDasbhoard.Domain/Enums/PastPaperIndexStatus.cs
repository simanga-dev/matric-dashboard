namespace MatricDasbhoard.Domain.Enums;

/// <summary>
/// The outcome of the last attempt to index a past paper's text.
/// </summary>
public enum PastPaperIndexStatus
{
    /// <summary>The paper's text was extracted and its chunks are searchable.</summary>
    Indexed = 0,

    /// <summary>
    /// The text could not be extracted for a reason tied to the document itself (corrupt, encrypted, too large,
    /// crashed or timed out). It is not retried until the stored object changes.
    /// </summary>
    Failed = 1,

    /// <summary>
    /// The paper has never been indexed and its last attempt failed for a transient reason (storage, extractor,
    /// or database unavailable). It is retried, after papers that were never attempted.
    /// </summary>
    Pending = 2
}
