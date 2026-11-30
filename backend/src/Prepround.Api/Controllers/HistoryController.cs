using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Authentication;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;
using Prepround.Application.History;
using Prepround.Domain.Shared;

namespace Prepround.Api.Controllers;

/// <summary>The signed-in user's history: results and seen questions kept in the account (ADR 007, sections 5 and 6).</summary>
[ApiController]
[Route("api/me")]
[Authorize]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class HistoryController : ControllerBase
{
    /// <summary>1 MB, as for <c>POST /api/tests</c>: 50 results of 100 answers or 10 000 seen ids fit in it.</summary>
    private const long MaxRequestBodySize = 1024 * 1024;

    private readonly IQueryHandler<GetHistoryQuery, HistoryListResponse> _getHistory;
    private readonly IQueryHandler<GetHistoryEntryQuery, HistoryEntryResponse> _getEntry;
    private readonly ICommandHandler<SaveResultsCommand, UploadResponse> _saveResults;
    private readonly ICommandHandler<SaveSeenCommand, UploadResponse> _saveSeen;
    private readonly ICommandHandler<ClearHistoryCommand, bool> _clear;

    public HistoryController(
        IQueryHandler<GetHistoryQuery, HistoryListResponse> getHistory,
        IQueryHandler<GetHistoryEntryQuery, HistoryEntryResponse> getEntry,
        ICommandHandler<SaveResultsCommand, UploadResponse> saveResults,
        ICommandHandler<SaveSeenCommand, UploadResponse> saveSeen,
        ICommandHandler<ClearHistoryCommand, bool> clear)
    {
        _getHistory = getHistory;
        _getEntry = getEntry;
        _saveResults = saveResults;
        _saveSeen = saveSeen;
        _clear = clear;
    }

    /// <summary>Every result, newest first, without answers.</summary>
    [HttpGet("results")]
    public async Task<ActionResult<HistoryListResponse>> GetResults(CancellationToken cancellationToken)
    {
        var result = await _getHistory.Handle(new GetHistoryQuery(User.GetUserId()), cancellationToken);
        return Ok(result.Value);
    }

    /// <summary>One result with its answers; someone else's or a missing one is 404.</summary>
    [HttpGet("results/{clientId:long}")]
    public async Task<ActionResult<HistoryEntryResponse>> GetResult(long clientId, CancellationToken cancellationToken)
    {
        var result = await _getEntry.Handle(new GetHistoryEntryQuery(User.GetUserId(), clientId), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.NotFoundError(result.Error);
    }

    /// <summary>Saves finished tests, 1–50 at a time; the server grades them itself.</summary>
    [HttpPost("results")]
    [RequestSizeLimit(MaxRequestBodySize)]
    public async Task<ActionResult<UploadResponse>> SaveResults(
        SaveResultsRequest request, CancellationToken cancellationToken)
    {
        var result = await _saveResults.Handle(
            new SaveResultsCommand(User.GetUserId(), request.Results), cancellationToken);
        return Respond(result);
    }

    /// <summary>"Clear history": erases results and seen questions, the account stays.</summary>
    [HttpDelete("results")]
    public async Task<IActionResult> ClearResults(CancellationToken cancellationToken)
    {
        await _clear.Handle(new ClearHistoryCommand(User.GetUserId()), cancellationToken);
        return NoContent();
    }

    /// <summary>Adds the device's "already seen" to the account.</summary>
    [HttpPost("seen")]
    [RequestSizeLimit(MaxRequestBodySize)]
    public async Task<ActionResult<UploadResponse>> SaveSeen(SaveSeenRequest request, CancellationToken cancellationToken)
    {
        var result = await _saveSeen.Handle(
            new SaveSeenCommand(User.GetUserId(), request.QuestionIds), cancellationToken);
        return Respond(result);
    }

    /// <summary>The account was deleted after authentication: the same bodiless 401 as for a stale token.</summary>
    private ActionResult<UploadResponse> Respond(Result<UploadResponse> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error.Code == AuthErrors.AccountNotFoundCode ? Challenge() : this.BadRequestError(result.Error);
    }
}
