using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Accounts;

/// <summary>
/// Resolves a Bearer token to its session for the <c>Session</c> authentication scheme. A command, not a query:
/// it moves the session's last use forward.
/// </summary>
public sealed record AuthenticateSessionCommand(string Token) : ICommand<AuthenticatedSession>;

public sealed record AuthenticatedSession(Guid UserId, Guid SessionId);
