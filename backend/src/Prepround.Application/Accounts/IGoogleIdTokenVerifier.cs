using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

/// <summary>Checks a Google ID token (ADR 007, section 2); the implementation lives in Infrastructure.</summary>
public interface IGoogleIdTokenVerifier
{
    /// <summary>
    /// What the token says about the person when signature, issuer, audience, lifetime and <c>sub</c> all check out;
    /// <see cref="AuthErrors.InvalidCredential"/> otherwise, or <see cref="AuthErrors.SignInDisabled"/> when no
    /// Client ID is configured.
    /// </summary>
    Task<Result<GoogleIdentity>> VerifyAsync(string credential, CancellationToken cancellationToken);
}

/// <summary>Claims of a verified Google ID token.</summary>
/// <param name="Subject">Google's stable account id (<c>sub</c>); never empty.</param>
/// <param name="Email">Null when the token carries none. Sign-in never stores it; only a suggestion keeps it (ADR 009, section 4).</param>
/// <param name="EmailVerified">The <c>email_verified</c> claim; false when absent.</param>
public sealed record GoogleIdentity(string Subject, string? Email, bool EmailVerified);
