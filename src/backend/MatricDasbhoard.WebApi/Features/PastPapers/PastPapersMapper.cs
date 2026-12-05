using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.AskPastPapers;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.GetFacets;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.ListPastPapers;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.SearchPastPapers;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.UploadPastPaper;

namespace MatricDasbhoard.WebApi.Features.PastPapers;

/// <summary>
/// Maps past paper DTOs between application and WebApi layers.
/// </summary>
internal static class PastPapersMapper
{
    /// <summary>
    /// Maps a list request to the application input.
    /// </summary>
    public static ListPastPapersInput ToInput(this ListPastPapersRequest request) => new(
        Search: request.Search,
        Subject: request.Subject,
        Year: request.Year,
        Session: request.Session,
        Grade: request.Grade,
        Language: request.Language,
        PaperNumber: request.PaperNumber,
        Kind: request.Kind,
        Sort: request.Sort,
        PageNumber: request.PageNumber,
        PageSize: request.PageSize);

    /// <summary>
    /// Maps a content search request to the application input.
    /// </summary>
    public static SearchPastPapersInput ToInput(this SearchPastPapersRequest request) => new(
        Query: request.Q,
        Filter: new PastPaperFilterInput(request.Subject, request.Year, request.Session, request.Grade,
            request.Language, request.PaperNumber, request.Kind),
        PageNumber: request.PageNumber,
        PageSize: request.PageSize);

    /// <summary>
    /// Maps a page of search results to the paginated response.
    /// </summary>
    public static SearchPastPapersResponse ToResponse(this PastPaperSearchOutput output) => new()
    {
        Items = output.Items.Select(i => new PastPaperSearchResultResponse
        {
            Paper = i.Paper.ToResponse(),
            Hits = i.Hits.Select(h => new PastPaperSearchHitResponse
            {
                PageNumber = h.PageNumber,
                Snippet = h.Snippet
            }).ToList(),
            Score = i.Score
        }).ToList(),
        TotalCount = output.TotalCount,
        PageNumber = output.PageNumber,
        PageSize = output.PageSize
    };

    /// <summary>
    /// Maps a question request to the application input.
    /// </summary>
    public static AskPastPapersInput ToInput(this AskPastPapersRequest request) => new(
        Question: request.Question,
        Filter: new PastPaperFilterInput(request.Subject, request.Year, request.Session, request.Grade,
            request.Language, request.PaperNumber, request.Kind));

    /// <summary>
    /// Maps a generated answer to the response.
    /// </summary>
    public static AskPastPapersResponse ToResponse(this PastPaperAnswerOutput output) => new()
    {
        Answer = output.Answer,
        Citations = output.Citations.Select(c => new PastPaperCitationResponse
        {
            Index = c.Index,
            Paper = c.Paper.ToResponse(),
            PageNumber = c.PageNumber
        }).ToList()
    };

    /// <summary>
    /// Maps a validated upload request to the application input. The caller owns and disposes
    /// <paramref name="content"/>.
    /// </summary>
    public static UploadPastPaperInput ToInput(this UploadPastPaperRequest request, Stream content) => new(
        Content: content,
        ContentLength: request.File.Length,
        UploadedFileName: request.File.FileName,
        Subject: request.Subject,
        Year: request.Year,
        Session: request.Session,
        FileName: request.FileName);

    /// <summary>
    /// Maps a page of papers to the paginated response.
    /// </summary>
    public static ListPastPapersResponse ToResponse(this PastPaperListOutput output) => new()
    {
        Items = output.Items.Select(p => p.ToResponse()).ToList(),
        TotalCount = output.TotalCount,
        PageNumber = output.PageNumber,
        PageSize = output.PageSize
    };

    /// <summary>
    /// Maps a single paper.
    /// </summary>
    public static PastPaperResponse ToResponse(this PastPaperOutput output) => new()
    {
        Id = output.Id,
        Title = output.Title,
        Subject = output.Subject,
        Year = output.Year,
        Session = output.Session,
        Grade = output.Grade,
        PaperNumber = output.PaperNumber,
        Kind = output.Kind,
        Language = output.Language,
        Variant = output.Variant,
        FileType = output.FileType,
        SizeBytes = output.SizeBytes,
        MemoId = output.MemoId
    };

    /// <summary>
    /// Maps catalog facets.
    /// </summary>
    public static PastPaperFacetsResponse ToResponse(this PastPaperFacetsOutput output) => new()
    {
        Subjects = output.Subjects,
        Years = output.Years,
        Sessions = output.Sessions,
        Languages = output.Languages,
        Grades = output.Grades,
        Kinds = output.Kinds,
        PaperNumbers = output.PaperNumbers
    };
}
