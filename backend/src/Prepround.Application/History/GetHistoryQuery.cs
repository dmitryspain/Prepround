using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.History;

/// <summary><c>GET /api/me/results</c>: every result of the account, newest first, without answers (ADR 007, section 5).</summary>
public sealed record GetHistoryQuery(Guid UserId) : IQuery<HistoryListResponse>;

/// <param name="Results">At most <see cref="HistoryLimits.MaxResultsPerUser"/>, so there are no pages.</param>
public sealed record HistoryListResponse(IReadOnlyList<HistorySummaryResponse> Results);

/// <summary>A history entry of the frontend without <c>answers</c>.</summary>
/// <param name="Id">The device history id the result was saved under (<c>ClientId</c>), not the database id.</param>
/// <param name="Topics">Weakest topic first.</param>
public sealed record HistorySummaryResponse(
    long Id,
    DateTimeOffset FinishedAt,
    HistorySetup Setup,
    int Correct,
    int Total,
    int Percent,
    long ElapsedMs,
    IReadOnlyList<HistoryTopicScore> Topics);
