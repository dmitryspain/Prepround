using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Accounts;

/// <summary><c>DELETE /api/me</c>: the account and everything in it, at once, with no undo (ADR 007, section 7).</summary>
/// <remarks>The response is true when the user row was deleted, false when it was already gone.</remarks>
public sealed record DeleteAccountCommand(Guid UserId) : ICommand<bool>;
