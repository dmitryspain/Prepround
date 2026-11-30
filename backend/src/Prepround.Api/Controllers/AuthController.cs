using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Prepround.Api.Authentication;
using Prepround.Api.Extensions;
using Prepround.Api.RateLimiting;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;

namespace Prepround.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    /// <summary>16 KB: a Google ID token is about 1 KB, so anything far bigger is not one.</summary>
    private const long MaxSignInBodySize = 16 * 1024;

    private readonly ICommandHandler<SignInWithGoogleCommand, SignInResponse> _signIn;
    private readonly ICommandHandler<SignOutCommand, bool> _signOut;

    public AuthController(
        ICommandHandler<SignInWithGoogleCommand, SignInResponse> signIn,
        ICommandHandler<SignOutCommand, bool> signOut)
    {
        _signIn = signIn;
        _signOut = signOut;
    }

    /// <summary>Exchanges a Google ID token for a session token (ADR 007, section 2); 503 while sign-in is off.</summary>
    [HttpPost("google")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [RequestSizeLimit(MaxSignInBodySize)]
    public async Task<ActionResult<SignInResponse>> SignInWithGoogle(
        SignInWithGoogleCommand command, CancellationToken cancellationToken)
    {
        var result = await _signIn.Handle(command, cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error.Code == AuthErrors.SignInDisabledCode
            ? this.ServiceUnavailableError(result.Error)
            : this.BadRequestError(result.Error);
    }

    /// <summary>Signs this device out: the session row is deleted and its token stops working.</summary>
    [HttpDelete("session")]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.Account)]
    public async Task<IActionResult> SignOut(CancellationToken cancellationToken)
    {
        // Already gone (a parallel sign-out) is the same outcome, so it is not an error.
        await _signOut.Handle(new SignOutCommand(User.GetSessionId()), cancellationToken);
        return NoContent();
    }
}
