using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Accounts;

/// <summary><c>DELETE /api/auth/session</c>: ends the session the request was authenticated with.</summary>
/// <remarks>The response is true when the session row was deleted, false when it was already gone.</remarks>
public sealed record SignOutCommand(Guid SessionId) : ICommand<bool>;
