using Prepround.Domain.Accounts;

namespace Prepround.Application.Accounts;

/// <summary>Users, identities and sessions. The implementation lives in Infrastructure, so Application stays free of EF Core.</summary>
public interface IAccountRepository
{
    /// <summary>The user signed in by this provider account, tracked; null on the first sign-in.</summary>
    Task<User?> FindUserByIdentityAsync(string provider, string subject, CancellationToken cancellationToken);

    /// <summary>Every session of the user, tracked, expired ones included, so sign-in can remove them.</summary>
    Task<IReadOnlyList<UserSession>> GetSessionsAsync(Guid userId, CancellationToken cancellationToken);

    void AddUser(User user);

    void AddIdentity(UserIdentity identity);

    void AddSession(UserSession session);

    void RemoveSessions(IEnumerable<UserSession> sessions);

    /// <summary>
    /// Writes the tracked changes in one transaction. A concurrent request that took a unique key or removed a row
    /// being changed is not an exception: nothing is written, the tracked changes are dropped, and the result is false.
    /// </summary>
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>The session with this token hash, untracked; null when there is none.</summary>
    Task<UserSession?> FindSessionAsync(byte[] tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Moves last use and expiry straight in the database; a session deleted meanwhile is simply not updated,
    /// so a sign-out racing with a request is not an error.
    /// </summary>
    Task TouchSessionAsync(Guid sessionId, DateTimeOffset lastUsedAt, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <returns>False when the session was already gone.</returns>
    Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Anonymizes the user's suggestions and deletes the user in one transaction; the database cascades the delete to
    /// identities, sessions, results and seen questions.
    /// </summary>
    /// <returns>False when the user was already gone.</returns>
    Task<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>When the account was created and its first provider; null when the user is gone.</summary>
    Task<AccountSummary?> GetSummaryAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Every saved result of the user, untracked, oldest first.</summary>
    Task<IReadOnlyList<TestResult>> GetResultsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Ids of every question the user has seen, in ordinal order.</summary>
    Task<IReadOnlyList<string>> GetSeenQuestionIdsAsync(Guid userId, CancellationToken cancellationToken);
}

/// <param name="Provider">One of <see cref="IdentityProviders"/>.</param>
public sealed record AccountSummary(DateTimeOffset CreatedAt, string Provider);
