using Microsoft.EntityFrameworkCore;
using Prepround.Application.History;
using Prepround.Domain.Accounts;

namespace Prepround.Infrastructure.Repositories;

public sealed class HistoryRepository : IHistoryRepository
{
    private readonly PreproundContext _context;

    public HistoryRepository(PreproundContext context)
    {
        _context = context;
    }

    /// <summary>A projection: the answers, the biggest column, stay in the database.</summary>
    public async Task<IReadOnlyList<StoredResultSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken) =>
        await _context.TestResults.AsNoTracking()
            .Where(result => result.UserId == userId)
            .OrderByDescending(result => result.FinishedAt)
            .ThenByDescending(result => result.ClientId)
            .Select(result => new StoredResultSummary(
                result.ClientId,
                result.FinishedAt,
                result.Setup,
                result.Correct,
                result.Total,
                result.Percent,
                result.ElapsedMs,
                result.Topics))
            .ToListAsync(cancellationToken);

    public Task<TestResult?> FindAsync(Guid userId, long clientId, CancellationToken cancellationToken) =>
        _context.TestResults.AsNoTracking()
            .SingleOrDefaultAsync(result => result.UserId == userId && result.ClientId == clientId, cancellationToken);

    public async Task<IReadOnlySet<string>> GetExistingFieldIdsAsync(
        IReadOnlyCollection<string> fieldIds, CancellationToken cancellationToken)
    {
        var ids = fieldIds.ToArray();
        var existing = await _context.Fields.AsNoTracking()
            .Where(field => ids.Contains(field.Id))
            .Select(field => field.Id)
            .ToListAsync(cancellationToken);

        return existing.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Id, topic and options only: text and explanations of the questions are not needed to grade.</summary>
    public async Task<IReadOnlyList<GradingQuestion>> GetGradingQuestionsAsync(
        IReadOnlyCollection<string> questionIds, CancellationToken cancellationToken)
    {
        var ids = questionIds.ToArray();

        return await _context.Questions.AsNoTracking()
            .Where(question => ids.Contains(question.Id))
            .Select(question => new GradingQuestion(question.Id, question.TopicId, question.Options))
            .ToListAsync(cancellationToken);
    }

    public async Task<HistoryWrite> AddResultsAsync(
        Guid userId,
        IReadOnlyList<TestResult> results,
        IReadOnlyDictionary<long, IReadOnlyList<ShownQuestion>> shown,
        int maxResults,
        int maxSeen,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(userId, cancellationToken))
        {
            return new HistoryWrite(HistoryWriteStatus.AccountNotFound, 0);
        }

        // Idempotent by (UserId, ClientId): the user's row is held, so no other upload adds the same id meanwhile.
        var clientIds = results.Select(result => result.ClientId).ToArray();
        var existing = (await _context.TestResults
                .Where(result => result.UserId == userId && clientIds.Contains(result.ClientId))
                .Select(result => result.ClientId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var added = results.Where(result => !existing.Contains(result.ClientId)).ToList();
        _context.TestResults.AddRange(added);
        await _context.SaveChangesAsync(cancellationToken);

        // The newest stay, as on the device: a result older than all the kept ones is dropped right after it is added.
        var overflow = await _context.TestResults
            .Where(result => result.UserId == userId)
            .OrderByDescending(result => result.FinishedAt)
            .ThenByDescending(result => result.ClientId)
            .Skip(maxResults)
            .Select(result => result.Id)
            .ToListAsync(cancellationToken);
        if (overflow.Count > 0)
        {
            await _context.TestResults
                .Where(result => overflow.Contains(result.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        // Only the added results: a repeated upload must not start a round over again.
        foreach (var result in added.OrderBy(result => result.FinishedAt).ThenBy(result => result.ClientId))
        {
            if (shown.TryGetValue(result.ClientId, out var questions))
            {
                await MarkSeenAsync(userId, questions, maxSeen, cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new HistoryWrite(HistoryWriteStatus.Done, added.Count);
    }

    public async Task<HistoryWrite> AddSeenAsync(
        Guid userId, IReadOnlyCollection<string> questionIds, int maxSeen, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockUserAsync(userId, cancellationToken))
        {
            return new HistoryWrite(HistoryWriteStatus.AccountNotFound, 0);
        }

        var unseen = await GetUnseenAsync(userId, questionIds, cancellationToken);
        if (await CountSeenAsync(userId, cancellationToken) + unseen.Count > maxSeen)
        {
            return new HistoryWrite(HistoryWriteStatus.SeenLimitExceeded, 0);
        }

        await InsertSeenAsync(userId, unseen.ToArray(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new HistoryWrite(HistoryWriteStatus.Done, unseen.Count);
    }

    public async Task ClearAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        await _context.TestResults.Where(result => result.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _context.UserSeenQuestions.Where(seen => seen.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// <c>SELECT … FOR UPDATE</c> on the user's row until the transaction ends: writes of one user's history run one
    /// after another, so the limits and idempotency hold under parallel requests. False when the user is gone.
    /// </summary>
    private async Task<bool> LockUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var locked = await _context.Database
            .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "Users" WHERE "Id" = {userId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return locked.Count > 0;
    }

    /// <summary>
    /// The server picks a seen question only when the topic has no unseen ones left (spec 5.2), so a seen question in
    /// the test means the round of its topic is over: the topic's seen questions go, and this test's start the next
    /// round. Past the limit the questions are not marked seen rather than failing the upload of a finished test.
    /// </summary>
    private async Task MarkSeenAsync(
        Guid userId, IReadOnlyList<ShownQuestion> questions, int maxSeen, CancellationToken cancellationToken)
    {
        var ids = questions.Select(question => question.QuestionId).ToList();
        var unseen = await GetUnseenAsync(userId, ids, cancellationToken);
        var unseenSet = unseen.ToHashSet(StringComparer.Ordinal);
        var finished = questions.Where(question => !unseenSet.Contains(question.QuestionId))
            .Select(question => question.TopicId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (finished.Length > 0)
        {
            // Every question of the topic, active or not: a deactivated one may still be among the seen.
            var topicQuestionIds = _context.Questions
                .Where(question => finished.Contains(question.TopicId))
                .Select(question => question.Id);
            await _context.UserSeenQuestions
                .Where(seen => seen.UserId == userId && topicQuestionIds.Contains(seen.QuestionId))
                .ExecuteDeleteAsync(cancellationToken);
            unseen = await GetUnseenAsync(userId, ids, cancellationToken);
        }

        var room = maxSeen - await CountSeenAsync(userId, cancellationToken);
        await InsertSeenAsync(userId, unseen.Take(Math.Max(room, 0)).ToArray(), cancellationToken);
    }

    /// <summary>The ids the user has not seen yet, in the order given.</summary>
    private async Task<List<string>> GetUnseenAsync(
        Guid userId, IReadOnlyCollection<string> questionIds, CancellationToken cancellationToken)
    {
        var ids = questionIds.Distinct(StringComparer.Ordinal).ToArray();
        var seen = (await _context.UserSeenQuestions
                .Where(seen => seen.UserId == userId && ids.Contains(seen.QuestionId))
                .Select(seen => seen.QuestionId)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        return ids.Where(id => !seen.Contains(id)).ToList();
    }

    private Task<int> CountSeenAsync(Guid userId, CancellationToken cancellationToken) =>
        _context.UserSeenQuestions.CountAsync(seen => seen.UserId == userId, cancellationToken);

    /// <summary>One statement for up to 10 000 ids instead of a row per command.</summary>
    private async Task InsertSeenAsync(Guid userId, string[] questionIds, CancellationToken cancellationToken)
    {
        if (questionIds.Length == 0)
        {
            return;
        }

        await _context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "UserSeenQuestions" ("UserId", "QuestionId")
             SELECT {userId}, unnest({questionIds})
             ON CONFLICT DO NOTHING
             """,
            cancellationToken);
    }
}
