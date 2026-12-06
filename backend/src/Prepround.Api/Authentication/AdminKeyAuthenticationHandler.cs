using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Prepround.Infrastructure.Auth;

namespace Prepround.Api.Authentication;

/// <summary>
/// The <c>AdminKey</c> scheme: machine access of the main session to <c>/api/admin/*</c> (ADR 009, section 5). The
/// SHA-256 of <c>X-Admin-Key</c> is compared in constant time with <c>Admin:ApiKeySha256</c>; without that setting the
/// scheme never authenticates anybody. Used only by the <see cref="AdminPolicy"/>, so the key opens nothing else.
/// </summary>
public sealed class AdminKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "AdminKey";

    public const string HeaderName = "X-Admin-Key";

    /// <summary>Marks a principal authenticated by the key; <see cref="AdminAuthorizationHandler"/> lets it through.</summary>
    public const string AdminKeyClaim = "admin_key";

    private readonly AdminSettings _settings;

    public AdminKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        AdminSettings settings)
        : base(options, logger, encoder)
    {
        _settings = settings;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (_settings.ApiKeySha256 is not { } expected
            || Request.Headers[HeaderName] is not [{ Length: > 0 } key])
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            // Fixed text: neither the key nor its hash reaches the log line the base class writes.
            return Task.FromResult(AuthenticateResult.Fail("Invalid admin key."));
        }

        var identity = new ClaimsIdentity([new Claim(AdminKeyClaim, "true")], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
