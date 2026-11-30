namespace Prepround.Application.History;

/// <summary>Bounds of the account history (ADR 007, sections 3, 5, 6 and 8).</summary>
public static class HistoryLimits
{
    /// <summary>Results kept per user, as <c>HISTORY_LIMIT</c> on the device; a newer one pushes out the oldest.</summary>
    public const int MaxResultsPerUser = 200;

    /// <summary>Results in one upload: 50 of 100 answers each stay well under the 1 MB body limit.</summary>
    public const int MaxBatchSize = 50;

    /// <summary>Seen questions kept per user, and ids in one <c>POST /api/me/seen</c>.</summary>
    public const int MaxSeenPerUser = 10_000;

    /// <summary>Longest id accepted in setups and seen lists; content ids are far shorter.</summary>
    public const int MaxIdLength = 100;

    /// <summary>Clocks of devices drift, so a result may finish a little "in the future" of the server.</summary>
    public static readonly TimeSpan FinishedAtTolerance = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan MaxElapsed = TimeSpan.FromHours(24);
}
