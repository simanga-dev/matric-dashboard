using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Identity.Constants;
using MatricDasbhoard.WebApi.Authorization;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.AskPastPapers;
using MatricDasbhoard.WebApi.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatricDasbhoard.WebApi.Features.PastPapers;

/// <summary>
/// Authenticated question answering over past paper content. Kept separate from the anonymous
/// <see cref="PastPapersController"/> so its class-level <c>[AllowAnonymous]</c> never applies here: every call
/// costs money, so callers must sign in, hold <see cref="AppPermissions.PastPapers.Ask"/>, and are rate limited.
/// </summary>
[Route("api/v1/past-papers")]
[Tags("PastPapers")]
public class PastPaperAskController(IPastPaperAskService pastPaperAskService) : ApiController
{
    /// <summary>
    /// Answers a question using only indexed past paper text, citing sources as [n]. The best-matching pages
    /// (optionally limited by the filters) are sent to a language model that is instructed to answer only from
    /// them and to say when they do not cover the question. Answers can still be wrong; check the cited pages.
    /// </summary>
    /// <param name="request">The question and optional filters.</param>
    /// <response code="200">Returns the answer and the cited sources.</response>
    /// <response code="400">If the question is missing, shorter than 5 or longer than 500 characters, or a filter is invalid.</response>
    /// <response code="401">If the user is not authenticated.</response>
    /// <response code="403">If the user lacks the past paper question permission or has not confirmed their email address.</response>
    /// <response code="429">If the user exceeds the question rate limit.</response>
    /// <response code="503">If question answering is not configured, or the language model, catalog, or index is unavailable.</response>
    [HttpPost("ask")]
    [RequirePermission(AppPermissions.PastPapers.Ask)]
    [EnableRateLimiting(RateLimitPolicies.PastPaperAsk)]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(AskPastPapersResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AskPastPapersResponse>> Ask(
        [FromBody] AskPastPapersRequest request,
        CancellationToken cancellationToken)
    {
        var result = await pastPaperAskService.AskAsync(request.ToInput(), cancellationToken);
        if (!result.IsSuccess)
        {
            return ProblemFactory.Create(result.Error, result.ErrorType);
        }

        return Ok(result.Value.ToResponse());
    }
}
