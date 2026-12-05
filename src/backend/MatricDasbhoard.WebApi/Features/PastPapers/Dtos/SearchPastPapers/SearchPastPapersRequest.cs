using System.ComponentModel;
using JetBrains.Annotations;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.WebApi.Shared;
using Microsoft.AspNetCore.Mvc;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.SearchPastPapers;

/// <summary>
/// Query parameters for searching past paper content. Page size defaults to 10 (maximum 50).
/// </summary>
public class SearchPastPapersRequest : PaginatedRequest
{
    /// <summary>
    /// Default number of papers per page.
    /// </summary>
    public const int DefaultPageSize = 10;

    /// <summary>
    /// Largest accepted page size.
    /// </summary>
    public const int MaxPageSize = 50;

    /// <summary>
    /// Initializes the request with the search default page size.
    /// </summary>
    public SearchPastPapersRequest()
    {
        PageSize = DefaultPageSize;
    }

    /// <summary>
    /// The text to search for (2-200 characters). Supports web search syntax: "quoted phrases", or, and -excluded.
    /// When no page contains every word, papers containing any of the words are returned instead.
    /// </summary>
    [FromQuery(Name = "q")]
    [Description("The text to search for (2-200 characters). Supports web search syntax: \"quoted phrases\", or, and -excluded. When no page contains every word, papers containing any of the words are returned instead.")]
    public string Q { get; [UsedImplicitly] set; } = string.Empty;

    /// <summary>
    /// Optional exact subject name (case-insensitive), as returned by the facets endpoint.
    /// </summary>
    [Description("Optional exact subject name (case-insensitive), as returned by the facets endpoint.")]
    public string? Subject { get; [UsedImplicitly] set; }

    /// <summary>
    /// Optional year the paper was written.
    /// </summary>
    [Description("Optional year the paper was written.")]
    public int? Year { get; [UsedImplicitly] set; }

    /// <summary>
    /// Optional examination sitting.
    /// </summary>
    [Description("Optional examination sitting.")]
    public PastPaperSession? Session { get; [UsedImplicitly] set; }

    /// <summary>
    /// Optional grade (10, 11, or 12).
    /// </summary>
    [Description("Optional grade (10, 11, or 12).")]
    public int? Grade { get; [UsedImplicitly] set; }

    /// <summary>
    /// Optional language. English and Afrikaans also include bilingual papers.
    /// </summary>
    [Description("Optional language. English and Afrikaans also include bilingual papers.")]
    public PastPaperLanguage? Language { get; [UsedImplicitly] set; }

    /// <summary>
    /// Optional paper number (1-4).
    /// </summary>
    [Description("Optional paper number (1-4).")]
    public int? PaperNumber { get; [UsedImplicitly] set; }

    /// <summary>
    /// Optional document kind.
    /// </summary>
    [Description("Optional document kind.")]
    public PastPaperKind? Kind { get; [UsedImplicitly] set; }
}
