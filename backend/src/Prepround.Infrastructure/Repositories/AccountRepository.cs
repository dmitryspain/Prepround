using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prepround.Application.Accounts;
using Prepround.Domain.Accounts;

namespace Prepround.Infrastructure.Repositories;

public sealed class AccountRepository : IAccountRepository
{
    private readonly PreproundContext _context;

    public AccountRepository(PreproundContext context)
    {
        _context = context;
    }

    public Task<User?> FindUserByIdentityAsync(string provider, string subject, CancellationToken cancellationToken) =>
        _context.UserIdentities
            .Where(identity => identity.Provider == provider && identity.Subject == subject)
            .Join(_context.Users, identity => identity.UserId, user => user.Id, (_, user) => user)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<UserSession>> GetSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        await _context.UserSessions
            .Where(session => session.UserId == userId)
            .ToListAsync(cancellationToken);

    public void AddUser(User user) => _context.Users.Add(user);

    public void AddIdentity(UserIdentity identity) => _context.UserIdentities.Add(identity);

    public void AddSession(UserSession session) => _context.UserSessions.Add(session);

    public void RemoveSessions(IEnumerable<UserSession> sessions) => _context.UserSessions.RemoveRange(sessions);

    public async Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
        // A concurrency exception: a row this request updates or deletes (a stale session, the user) is already gone.
        catch (DbUpdateException exception)
            when (exception is DbUpdateConcurrencyException
                  || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Nothing was written: the transaction of SaveChanges rolled back. Dropping the tracked rows lets the
            // caller start over with what the other request wrote.
            _context.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>Untracked: the per-request write goes through <see cref="TouchSessionAsync"/>.</summary>
    public Task<UserSession?> FindSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        _context.UserSessions.AsNoTracking()
            .SingleOrDefaultAsync(session => session.TokenHash == tokenHash, cancellationToken);

    public Task TouchSessionAsync(
        Guid sessionId, DateTimeOffset lastUsedAt, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        _context.UserSessions
            .Where(session => session.Id == sessionId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(session => session.LastUsedAt, lastUsedAt)
                    .SetProperty(session => session.ExpiresAt, expiresAt),
                cancellationToken);

    public async Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken) =>
        await _context.UserSessions
            .Where(session => session.Id == sessionId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    /// <summary>
    /// One transaction: the user's row is locked first, so a suggestion being submitted meanwhile waits and then fails
    /// on the foreign key instead of slipping in with its email. The suggestions are anonymized in one UPDATE, and the
    /// DELETE cascades to the rest (ADR 007, section 7; ADR 009, section 4).
    /// </summary>
    public async Task<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var locked = await _context.Database
            .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "Users" WHERE "Id" = {userId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            return false;
        }

        // One statement that sets all three columns (what QuestionSuggestion.Anonymize does), not load-then-save: EF would
        // write only the columns it saw change, so a moderation transition committed in between could leave its
        // MailPending on an anonymized row. The UPDATE re-reads a row a concurrent transition just committed, and a
        // transition that comes later waits for this lock and then sees no email, so it owes no letter.
        await _context.QuestionSuggestions
            .Where(suggestion => suggestion.UserId == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(suggestion => suggestion.UserId, (Guid?)null)
                    .SetProperty(suggestion => suggestion.Email, (string?)null)
                    .SetProperty(suggestion => suggestion.MailPending, (string?)null),
                cancellationToken);
        await _context.Users
            .Where(user => user.Id == userId)
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// The earliest identity names the provider: today every user has exactly one. One statement, so an account deleted
    /// meanwhile reads as gone instead of as a user without an identity.
    /// </summary>
    public async Task<AccountSummary?> GetSummaryAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await _context.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new
            {
                user.CreatedAt,
                Provider = _context.UserIdentities
                    .Where(identity => identity.UserId == user.Id)
                    .OrderBy(identity => identity.CreatedAt)
                    .ThenBy(identity => identity.Provider)
                    .Select(identity => identity.Provider)
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        return user?.Provider is { } provider ? new AccountSummary(user.CreatedAt, provider) : null;
    }

    public async Task<IReadOnlyList<TestResult>> GetResultsAsync(Guid userId, CancellationToken cancellationToken) =>
        await _context.TestResults.AsNoTracking()
            .Where(result => result.UserId == userId)
            .OrderBy(result => result.FinishedAt)
            .ThenBy(result => result.ClientId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> GetSeenQuestionIdsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var ids = await _context.UserSeenQuestions.AsNoTracking()
            .Where(seen => seen.UserId == userId)
            .Select(seen => seen.QuestionId)
            .ToListAsync(cancellationToken);

        // Sorted here, not in SQL: the order must not depend on the database collation.
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }
}
