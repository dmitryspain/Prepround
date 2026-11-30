using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.History;

/// <summary><c>GET /api/me/results/{clientId}</c>: one result with its answers, the shape of a history entry of the frontend.</summary>
public sealed record GetHistoryEntryQuery(Guid UserId, long ClientId) : IQuery<HistoryEntryResponse>;

/// <param name="Id">The device history id the result was saved under (<c>ClientId</c>), not the database id.</param>
/// <param name="Topics">Weakest topic first.</param>
/// <param name="Answers">Every question of the test, in test order.</param>
public sealed record HistoryEntryResponse(
    long Id,
    DateTimeOffset FinishedAt,
    HistorySetup Setup,
    int Correct,
    int Total,
    int Percent,
    long ElapsedMs,
    IReadOnlyList<HistoryTopicScore> Topics,
    IReadOnlyList<HistoryAnswer> Answers);
