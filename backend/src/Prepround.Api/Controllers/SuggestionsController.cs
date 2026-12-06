using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Authentication;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;
using Prepround.Application.Suggestions;

namespace Prepround.Api.Controllers;

/// <summary>Questions suggested by signed-in people (ADR 009).</summary>
[ApiController]
[Route("api/suggestions")]
[Authorize]
[EnableRateLimiting(RateLimitPolicies.Suggestions)]
public class SuggestionsController : ControllerBase
{
    private readonly ICommandHandler<SubmitSuggestionCommand, SubmittedSuggestion> _submit;

    public SuggestionsController(ICommandHandler<SubmitSuggestionCommand, SubmittedSuggestion> submit)
    {
        _submit = submit;
    }

    /// <summary>Saves a suggestion as pending (spec 5.8); 503 while sign-in is off.</summary>
    [HttpPost]
    [RequestSizeLimit(SuggestionLimits.MaxRequestBodySize)]
    public async Task<ActionResult<SubmittedSuggestion>> Submit(
        SubmitSuggestionRequest request, CancellationToken cancellationToken)
    {
        var result = await _submit.Handle(new SubmitSuggestionCommand(User.GetUserId(), request), cancellationToken);
        if (result.IsSuccess)
        {
            // No Location: the person has no endpoint to read a suggestion back (ADR 009, section 2).
            return StatusCode(StatusCodes.Status201Created, result.Value);
        }

        return result.Error.Code switch
        {
            AuthErrors.SignInDisabledCode => this.ServiceUnavailableError(result.Error),
            // The account was deleted after authentication: the same bodiless 401 as for a stale token.
            AuthErrors.AccountNotFoundCode => Challenge(),
            _ => this.BadRequestError(result.Error),
        };
    }
}
