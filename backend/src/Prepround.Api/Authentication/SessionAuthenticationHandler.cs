using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Accounts;

namespace Prepround.Api.Authentication;

/// <summary>
/// The <c>Session</c> scheme: <c>Authorization: Bearer &lt;token&gt;</c> → hash → session (ADR 007, section 2).
/// Runs only for endpoints with <c>[Authorize]</c> or <see cref="OptionalSessionAttribute"/>. A request without a Bearer
/// token stays anonymous; a missing or expired session fails, and the default challenge answers 401 with no body.
/// </summary>
public sealed class SessionAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "Session";

    private const string BearerScheme = "Bearer";

    private readonly ICommandHandler<AuthenticateSessionCommand, AuthenticatedSession> _handler;

    public SessionAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ICommandHandler<AuthenticateSessionCommand, AuthenticatedSession> handler)
        : base(options, logger, encoder)
    {
        _handler = handler;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Only endpoints that use a session pay for the lookup: a Bearer header sent to /api/health or /api/catalog
        // never reaches the database.
        var metadata = Context.GetEndpoint()?.Metadata;
        if (metadata?.GetMetadata<IAuthorizeData>() is null && metadata?.GetMetadata<OptionalSessionAttribute>() is null)
        {
            return AuthenticateResult.NoResult();
        }

        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !string.Equals(header.Scheme, BearerScheme, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var session = await _handler.Handle(new AuthenticateSessionCommand(header.Parameter ?? string.Empty), Context.RequestAborted);
        if (session.IsFailure)
        {
            // The message is fixed text: the token never reaches the log line the base class writes.
            return AuthenticateResult.Fail(session.Error.Message);
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, session.Value.UserId.ToString()),
                new Claim(SessionClaims.SessionId, session.Value.SessionId.ToString()),
            ],
            SchemeName);

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
