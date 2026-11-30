using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.History;

/// <summary>The body of <c>POST /api/me/seen</c>: the "already seen" of the device, moved into the account (ADR 007, section 5).</summary>
/// <param name="QuestionIds">Nullable so a missing list gets its own code instead of a generic model-binding error.</param>
public sealed record SaveSeenRequest(IReadOnlyList<string?>? QuestionIds);

/// <summary><c>POST /api/me/seen</c>: duplicates and ids the account has already are skipped.</summary>
public sealed record SaveSeenCommand(Guid UserId, IReadOnlyList<string?>? QuestionIds) : ICommand<UploadResponse>;
