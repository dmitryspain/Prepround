namespace Prepround.Infrastructure.Auth;

/// <summary>Google sign-in settings from configuration (ADR 007, section 2).</summary>
/// <param name="ClientId">
/// The OAuth Client ID the ID tokens must be issued for (<c>aud</c>). Not a secret: the frontend shows it to Google
/// anyway. Empty or missing turns sign-in off while the rest of the API keeps working.
/// </param>
public sealed record GoogleAuthSettings(string? ClientId)
{
    public const string ClientIdKey = "Auth:Google:ClientId";
}
