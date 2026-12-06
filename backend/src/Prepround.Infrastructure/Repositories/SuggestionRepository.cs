using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prepround.Application.Suggestions;
using Prepround.Domain.Accounts;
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
}
