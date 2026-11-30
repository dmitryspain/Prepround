using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Accounts;

/// <summary><c>POST /api/auth/google</c> (ADR 007, section 2).</summary>
/// <param name="Credential">The Google ID token from Sign in with Google; nullable so a missing one gets its own code.</param>
public sealed record SignInWithGoogleCommand(string? Credential) : ICommand<SignInResponse>;
