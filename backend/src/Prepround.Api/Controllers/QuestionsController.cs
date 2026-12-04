using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Questions;

namespace Prepround.Api.Controllers;

[ApiController]
public class QuestionsController : ControllerBase
{
    private readonly IQueryHandler<GetQuestionsQuery, QuestionsResponse> _handler;

    public QuestionsController(IQueryHandler<GetQuestionsQuery, QuestionsResponse> handler)
    {
        _handler = handler;
    }

    /// <summary>
    /// Active questions by id with correct answers, explanations and sources, for the review of a saved test
    /// (spec 5.7). Anonymous: the same questions for everyone, so no session is read.
    /// </summary>
    /// <param name="ids"><c>?ids=</c>, repeated; the handler checks them after the language.</param>
    /// <param name="language"><c>?lang=</c>; the handler checks it first.</param>
    [HttpGet("/api/questions")]
    [EnableRateLimiting(RateLimitPolicies.Questions)]
    public async Task<ActionResult<QuestionsResponse>> Get(
        [FromQuery(Name = "ids")] string?[]? ids,
        [FromQuery(Name = "lang")] string? language,
        CancellationToken cancellationToken)
    {
        var result = await _handler.Handle(new GetQuestionsQuery(ids, language), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.BadRequestError(result.Error);
    }
}
