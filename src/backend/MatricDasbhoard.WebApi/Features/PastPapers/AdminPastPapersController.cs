using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Application.Identity.Constants;
using MatricDasbhoard.WebApi.Authorization;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.UploadPastPaper;
using MatricDasbhoard.WebApi.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatricDasbhoard.WebApi.Features.PastPapers;

/// <summary>
/// Authenticated write endpoints for the past paper catalog. Kept separate from the anonymous
/// <see cref="PastPapersController"/> so its class-level <c>[AllowAnonymous]</c> never applies here.
/// </summary>
[Route("api/v1/past-papers")]
[Tags("PastPapers")]
public class AdminPastPapersController(IPastPaperAdminService pastPaperAdminService) : ApiController
{
    /// <summary>
    /// Uploads a PDF past paper into the catalog. The file is stored under the session and subject
    /// folders derived from the form fields, and the cached catalog is invalidated so the paper is listed
    /// immediately. Thumbnail generation and text indexing are queued in the background; until they
    /// finish, the thumbnail endpoint returns 404 and the paper does not appear in content search.
    /// </summary>
    /// <param name="request">The multipart form: the PDF file, subject, year, session, and optional display name.</param>
    /// <returns>The created paper.</returns>
    /// <response code="201">The paper was stored; the Location header points at its file endpoint.</response>
    /// <response code="400">If the file is not a PDF within 50 MB, or a form field is missing or invalid.</response>
    /// <response code="401">If the user is not authenticated.</response>
    /// <response code="403">If the user lacks the past paper management permission.</response>
    /// <response code="409">If a paper with the same name already exists for the subject, year, and session.</response>
    /// <response code="429">If the caller exceeds the upload rate or concurrency limit.</response>
    /// <response code="503">If object storage cannot be listed or rejects the upload.</response>
    [HttpPost]
    [RequirePermission(AppPermissions.PastPapers.Manage)]
    [EnableRateLimiting(RateLimitPolicies.PastPaperUploads)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(PastPaperUploadRules.MaxRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PastPaperUploadRules.MaxRequestSizeBytes)]
    [ProducesResponseType(typeof(PastPaperResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<PastPaperResponse>> Upload(
        [FromForm] UploadPastPaperRequest request,
        CancellationToken cancellationToken)
    {
        // Stream straight from the buffered form file: no extra in-memory copy of the upload.
        await using var content = request.File.OpenReadStream();
        var result = await pastPaperAdminService.UploadAsync(request.ToInput(content), cancellationToken);
        if (!result.IsSuccess)
        {
            return ProblemFactory.Create(result.Error, result.ErrorType);
        }

        var response = result.Value.ToResponse();
        return Created($"/api/v1/past-papers/{response.Id}/file", response);
    }
}
