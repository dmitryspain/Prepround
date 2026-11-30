using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Authentication;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;

namespace Prepround.Api.Controllers;

/// <summary>The signed-in user's own account (ADR 007, sections 2 and 7).</summary>
[ApiController]
[Route("api/me")]
[Authorize]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class MeController : ControllerBase
{
    private readonly IQueryHandler<GetMeQuery, MeResponse> _getMe;
    private readonly ICommandHandler<DeleteAccountCommand, bool> _deleteAccount;
    private readonly IQueryHandler<ExportAccountQuery, AccountExport> _export;

    public MeController(
        IQueryHandler<GetMeQuery, MeResponse> getMe,
        ICommandHandler<DeleteAccountCommand, bool> deleteAccount,
        IQueryHandler<ExportAccountQuery, AccountExport> export)
    {
        _getMe = getMe;
        _deleteAccount = deleteAccount;
        _export = export;
    }

    [HttpGet]
    public async Task<ActionResult<MeResponse>> Get(CancellationToken cancellationToken)
    {
        var result = await _getMe.Handle(new GetMeQuery(User.GetUserId()), cancellationToken);

        // The account was deleted after authentication: the same bodiless 401 as for a stale token.
        return result.IsSuccess ? Ok(result.Value) : Challenge();
    }

    /// <summary>Deletes the account with everything in it, at once and for good (ADR 007, section 7).</summary>
    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken cancellationToken)
    {
        await _deleteAccount.Handle(new DeleteAccountCommand(User.GetUserId()), cancellationToken);
        return NoContent();
    }

    /// <summary>Everything the server keeps about the user, as JSON the frontend saves to a file (ADR 007, section 7).</summary>
    [HttpGet("export")]
    public async Task<ActionResult<AccountExport>> Export(CancellationToken cancellationToken)
    {
        var result = await _export.Handle(new ExportAccountQuery(User.GetUserId()), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Challenge();
    }
}
