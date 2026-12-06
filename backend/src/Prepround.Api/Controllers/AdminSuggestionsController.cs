using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Authentication;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Suggestions;
using Prepround.Domain.Shared;

namespace Prepround.Api.Controllers;

/// <summary>Moderation of suggested questions (spec 5.9, ADR 009). A non-uuid id matches no route: 404 without a body.</summary>
[ApiController]
[Route("api/admin/suggestions")]
[Authorize(Policy = AdminPolicy.Name)]
[EnableRateLimiting(RateLimitPolicies.Admin)]
public class AdminSuggestionsController : ControllerBase
{
    private readonly IQueryHandler<ListAdminSuggestionsQuery, AdminSuggestionList> _list;
    private readonly ICommandHandler<ApproveSuggestionCommand, SuggestionTransition> _approve;
    private readonly ICommandHandler<RejectSuggestionCommand, SuggestionTransition> _reject;
    private readonly ICommandHandler<PublishSuggestionCommand, SuggestionTransition> _publish;
    private readonly ICommandHandler<NotifySuggestionCommand, SuggestionTransition> _notify;

    public AdminSuggestionsController(
        IQueryHandler<ListAdminSuggestionsQuery, AdminSuggestionList> list,
        ICommandHandler<ApproveSuggestionCommand, SuggestionTransition> approve,
        ICommandHandler<RejectSuggestionCommand, SuggestionTransition> reject,
        ICommandHandler<PublishSuggestionCommand, SuggestionTransition> publish,
        ICommandHandler<NotifySuggestionCommand, SuggestionTransition> notify)
    {
        _list = list;
        _approve = approve;
        _reject = reject;
        _publish = publish;
        _notify = notify;
    }

    /// <summary>Suggestions in one status (pending by default), oldest first, without the email.</summary>
    [HttpGet]
    public async Task<ActionResult<AdminSuggestionList>> List([FromQuery] string? status, CancellationToken cancellationToken)
    {
        var result = await _list.Handle(new ListAdminSuggestionsQuery(status), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.BadRequestError(result.Error);
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<SuggestionTransition>> Approve(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await _approve.Handle(new ApproveSuggestionCommand(id), cancellationToken));

    [HttpPost("{id:guid}/reject")]
    public async Task<ActionResult<SuggestionTransition>> Reject(
        Guid id, RejectSuggestionRequest request, CancellationToken cancellationToken) =>
        ToResponse(await _reject.Handle(new RejectSuggestionCommand(id, request), cancellationToken));

    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<SuggestionTransition>> Publish(
        Guid id, PublishSuggestionRequest request, CancellationToken cancellationToken) =>
        ToResponse(await _publish.Handle(new PublishSuggestionCommand(id, request), cancellationToken));

    /// <summary>Retries the letter that is still owed.</summary>
    [HttpPost("{id:guid}/notify")]
    public async Task<ActionResult<SuggestionTransition>> Notify(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await _notify.Handle(new NotifySuggestionCommand(id), cancellationToken));

    /// <summary>A failed letter is still a 200: the transition is saved and <c>mailSent</c> says false.</summary>
    private ActionResult<SuggestionTransition> ToResponse(Result<SuggestionTransition> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error.Code == SuggestionReviewErrors.NotFoundCode
            ? this.NotFoundError(result.Error)
            : this.BadRequestError(result.Error);
    }
}
