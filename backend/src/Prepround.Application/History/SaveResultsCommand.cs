using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.History;

/// <summary>
/// The body of <c>POST /api/me/results</c>. Members are nullable, so a missing value reaches the handler and gets its own
/// error code instead of a generic model-binding error.
/// </summary>
public sealed record SaveResultsRequest(IReadOnlyList<ResultUpload?>? Results);

/// <summary>
/// <c>POST /api/me/results</c>: finished tests from a device or the outbox (ADR 007, sections 5 and 6). Idempotent by
/// the device id: a result the account has already stays as it is.
/// </summary>
public sealed record SaveResultsCommand(Guid UserId, IReadOnlyList<ResultUpload?>? Results) : ICommand<UploadResponse>;

/// <summary>
/// A history entry of the frontend as the server takes it. <c>correct</c>, <c>total</c>, <c>percent</c> and
/// <c>topics</c> are not read even when sent: the server counts them from the answers (ADR 007, section 6).
/// </summary>
/// <param name="Id">The device history id (milliseconds when the test finished); the key of idempotency.</param>
public sealed record ResultUpload(
    long? Id,
    DateTimeOffset? FinishedAt,
    ResultSetupUpload? Setup,
    long? ElapsedMs,
    IReadOnlyList<ResultAnswerUpload?>? Answers);

/// <param name="TimerEnabled">Missing reads as false.</param>
/// <param name="StackId">Optional; not checked against the catalog, like levels and topics.</param>
public sealed record ResultSetupUpload(
    string? FieldId,
    IReadOnlyList<string?>? LevelIds,
    IReadOnlyList<ResultSetupTopicUpload?>? Topics,
    bool? TimerEnabled,
    string? StackId = null);

public sealed record ResultSetupTopicUpload(string? TopicId, int Count);

/// <param name="SelectedKeys">Missing or empty: the question was left without an answer.</param>
public sealed record ResultAnswerUpload(string? QuestionId, IReadOnlyList<int>? SelectedKeys);
