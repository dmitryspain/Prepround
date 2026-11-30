using Prepround.Domain.Accounts;
using Prepround.Domain.Catalog;

namespace Prepround.Application.History;

/// <summary>Results and seen questions of an account. The implementation lives in Infrastructure, so Application stays free of EF Core.</summary>
public interface IHistoryRepository
{
    /// <summary>Every result of the user without its answers, untracked, newest first.</summary>
    Task<IReadOnlyList<StoredResultSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The user's result saved under this device id, untracked; null when the user has none (or it is someone else's).</summary>
    Task<TestResult?> FindAsync(Guid userId, long clientId, CancellationToken cancellationToken);

    /// <summary>Which of the ids are fields of the catalog, active or not.</summary>
    Task<IReadOnlySet<string>> GetExistingFieldIdsAsync(IReadOnlyCollection<string> fieldIds, CancellationToken cancellationToken);

    /// <summary>What grading needs of the questions, active or not; an unknown id is absent.</summary>
    Task<IReadOnlyList<GradingQuestion>> GetGradingQuestionsAsync(
        IReadOnlyCollection<string> questionIds, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction that holds the user's row, so uploads of one user never interleave: adds the results whose
    /// device id the user does not have yet (the others stay as they are), drops the oldest by <c>FinishedAt</c> beyond
    /// <paramref name="maxResults"/>, and marks <paramref name="seenQuestionIds"/> seen while the user has fewer than
    /// <paramref name="maxSeen"/>.
    /// </summary>
    /// <returns><see cref="HistoryWriteStatus.AccountNotFound"/> when the user is gone; otherwise how many results were added.</returns>
    Task<HistoryWrite> AddResultsAsync(
        Guid userId,
        IReadOnlyList<TestResult> results,
        IReadOnlyCollection<string> seenQuestionIds,
        int maxResults,
        int maxSeen,
        CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction that holds the user's row: adds the distinct ids the user has not seen yet, or nothing at all
    /// when the user would then have more than <paramref name="maxSeen"/>.
    /// </summary>
    /// <returns>How many ids were added; <see cref="HistoryWriteStatus.SeenLimitExceeded"/> or
    /// <see cref="HistoryWriteStatus.AccountNotFound"/> with nothing added.</returns>
    Task<HistoryWrite> AddSeenAsync(
        Guid userId, IReadOnlyCollection<string> questionIds, int maxSeen, CancellationToken cancellationToken);

    /// <summary>Deletes every result and seen question of the user in one transaction; the account stays.</summary>
    Task ClearAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>A result without its answers; the JSON columns as stored.</summary>
public sealed record StoredResultSummary(
    long ClientId,
    DateTimeOffset FinishedAt,
    string Setup,
    int Correct,
    int Total,
    int Percent,
    long ElapsedMs,
    string Topics);

/// <param name="Options">In file order: the index is the key.</param>
public sealed record GradingQuestion(string Id, string TopicId, IReadOnlyList<QuestionOption> Options);

public sealed record HistoryWrite(HistoryWriteStatus Status, int Added);

public enum HistoryWriteStatus
{
    Done,
    AccountNotFound,
    SeenLimitExceeded,
}
