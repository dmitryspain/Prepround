using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prepround.Application.Suggestions;
using Prepround.Domain.Accounts;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Infrastructure.Repositories;

public sealed class SuggestionRepository : ISuggestionRepository
{
    private readonly PreproundContext _context;

    public SuggestionRepository(PreproundContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<string>> GetActiveTopicFieldIdsAsync(string topicId, CancellationToken cancellationToken) =>
        await _context.Topics.AsNoTracking()
            .Where(topic => topic.Id == topicId && topic.IsActive)
            .Select(topic => topic.FieldId)
            .ToListAsync(cancellationToken);

    public async Task<string?> GetTopicTitleAsync(string topicId, string language, CancellationToken cancellationToken)
    {
        var topic = await _context.Topics.AsNoTracking()
            .Where(topic => topic.Id == topicId)
            .OrderByDescending(topic => topic.IsActive)
            .ThenBy(topic => topic.FieldId)
            .FirstOrDefaultAsync(cancellationToken);
        if (topic is null)
        {
            return null;
        }

        return topic.TitleTranslations.TryGetValue(language, out var title) ? title : topic.Title;
    }

    public Task<bool> IsActiveLevelAsync(
        IReadOnlyCollection<string> fieldIds, string levelId, CancellationToken cancellationToken) =>
        _context.Levels.AnyAsync(
            level => fieldIds.Contains(level.FieldId) && level.Id == levelId && level.IsActive, cancellationToken);

    public Task<bool> HasGoogleIdentityAsync(Guid userId, string subject, CancellationToken cancellationToken) =>
        _context.UserIdentities.AnyAsync(
            identity => identity.UserId == userId
                        && identity.Provider == IdentityProviders.Google
                        && identity.Subject == subject,
            cancellationToken);

    public Task<int> CountPendingAsync(Guid userId, CancellationToken cancellationToken) =>
        _context.QuestionSuggestions.CountAsync(
            suggestion => suggestion.UserId == userId && suggestion.Status == SuggestionStatuses.Pending,
            cancellationToken);

    public Task<int> CountPendingAsync(CancellationToken cancellationToken) =>
        _context.QuestionSuggestions.CountAsync(
            suggestion => suggestion.Status == SuggestionStatuses.Pending, cancellationToken);

    public async Task<bool> TryAddAsync(QuestionSuggestion suggestion, CancellationToken cancellationToken)
    {
        _context.QuestionSuggestions.Add(suggestion);
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
        // The user row is gone: the foreign key refuses the insert, and the transaction of SaveChanges rolled back.
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            _context.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<IReadOnlyList<QuestionSuggestion>> GetByUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await _context.QuestionSuggestions.AsNoTracking()
            .Where(suggestion => suggestion.UserId == userId)
            .OrderBy(suggestion => suggestion.CreatedAt)
            .ThenBy(suggestion => suggestion.Id)
            .ToListAsync(cancellationToken);

    public Task<QuestionSuggestion?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        _context.QuestionSuggestions.AsNoTracking()
            .SingleOrDefaultAsync(suggestion => suggestion.Id == id, cancellationToken);

    public async Task<IReadOnlyList<QuestionSuggestion>> ListByStatusAsync(
        string status, int limit, CancellationToken cancellationToken) =>
        await _context.QuestionSuggestions.AsNoTracking()
            .Where(suggestion => suggestion.Status == status)
            .OrderBy(suggestion => suggestion.CreatedAt)
            .ThenBy(suggestion => suggestion.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<bool> IsActiveQuestionAsync(string questionId, CancellationToken cancellationToken) =>
        _context.Questions.AnyAsync(question => question.Id == questionId && question.IsActive, cancellationToken);

    /// <summary>
    /// One transaction with the row locked (<c>FOR UPDATE</c>): a second moderator's request waits, then sees the new
    /// status and fails the transition, so one change sends one letter.
    /// </summary>
    public async Task<Result<QuestionSuggestion>> UpdateAsync(
        Guid id, Func<QuestionSuggestion, Result> change, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        // Not composed further: FOR UPDATE stays in the outermost query.
        var rows = await _context.QuestionSuggestions
            .FromSql($"""SELECT * FROM "QuestionSuggestions" WHERE "Id" = {id} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        if (rows is not [var suggestion])
        {
            return Result.Failure<QuestionSuggestion>(SuggestionReviewErrors.NotFound);
        }

        try
        {
            var changed = change(suggestion);
            if (changed.IsFailure)
            {
                // Disposing the transaction rolls it back; nothing was written.
                return Result.Failure<QuestionSuggestion>(changed.Error);
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return suggestion;
        }
        finally
        {
            // A tracked entity would shadow the row on the next lock in this scope (EF keeps tracked values).
            _context.Entry(suggestion).State = EntityState.Detached;
        }
    }
}
