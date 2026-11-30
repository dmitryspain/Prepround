using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.History;

/// <summary><c>DELETE /api/me/results</c>: "Clear history" in the account erases results and seen questions (spec 3.5, ADR 007 section 5).</summary>
/// <remarks>The response is always true: clearing an empty history is the same outcome.</remarks>
public sealed record ClearHistoryCommand(Guid UserId) : ICommand<bool>;
