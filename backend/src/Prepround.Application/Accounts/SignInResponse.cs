namespace Prepround.Application.Accounts;

/// <param name="Token">The opaque session token for <c>Authorization: Bearer</c>; the server keeps only its hash.</param>
/// <param name="ExpiresAt">When the session expires unless it is used before.</param>
public sealed record SignInResponse(string Token, DateTimeOffset ExpiresAt, SignedInUser User);

/// <summary>No name or email: they never reach the server (ADR 007, section 2).</summary>
public sealed record SignedInUser(DateTimeOffset CreatedAt);
