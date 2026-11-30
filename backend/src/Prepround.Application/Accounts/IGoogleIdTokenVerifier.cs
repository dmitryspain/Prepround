using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

/// <summary>Checks a Google ID token (ADR 007, section 2); the implementation lives in Infrastructure.</summary>
public interface IGoogleIdTokenVerifier
{
    /// <summary>
    /// The token's <c>sub</c> when signature, issuer, audience, lifetime and <c>sub</c> all check out;
    /// <see cref="AuthErrors.InvalidCredential"/> otherwise, or <see cref="AuthErrors.SignInDisabled"/> when no
    /// Client ID is configured.
    /// </summary>
    Task<Result<string>> VerifyAsync(string credential, CancellationToken cancellationToken);
}
