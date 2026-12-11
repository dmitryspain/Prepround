using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Theory;

namespace Prepround.Api.Controllers;

/// <summary>
/// Theory articles (spec 5.10, ADR 010). Anonymous: the same articles for everyone, so no session is read.
/// One rate-limit policy on the class, so both endpoints share the IP's 60 requests a minute.
/// </summary>
[ApiController]
[Route("api/theory")]
[EnableRateLimiting(RateLimitPolicies.Theory)]
public class TheoryController : ControllerBase
{
    private readonly IQueryHandler<GetTheoryListQuery, TheoryListResponse> _listHandler;
    private readonly IQueryHandler<GetTheoryArticleQuery, TheoryArticleResponse> _articleHandler;

    public TheoryController(
        IQueryHandler<GetTheoryListQuery, TheoryListResponse> listHandler,
        IQueryHandler<GetTheoryArticleQuery, TheoryArticleResponse> articleHandler)
    {
        _listHandler = listHandler;
        _articleHandler = articleHandler;
    }

    /// <summary>Articles available in the language of <c>?lang=</c>, without their sections.</summary>
    [HttpGet]
    public async Task<ActionResult<TheoryListResponse>> List(
        [FromQuery(Name = "lang")] string? language,
        CancellationToken cancellationToken)
    {
        var result = await _listHandler.Handle(new GetTheoryListQuery(language), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.BadRequestError(result.Error);
    }

    /// <summary>One article with its sections; a missing one is a 404, a bad language a 400.</summary>
    [HttpGet("{id}")]
    public async Task<ActionResult<TheoryArticleResponse>> Get(
        string id,
        [FromQuery(Name = "lang")] string? language,
        CancellationToken cancellationToken)
    {
        var result = await _articleHandler.Handle(new GetTheoryArticleQuery(id, language), cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error.Code == TheoryErrors.NotFoundCode
            ? this.NotFoundError(result.Error)
            : this.BadRequestError(result.Error);
    }
}
