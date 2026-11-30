namespace Prepround.Domain.Accounts;

/// <summary>
/// An account. Holds no personal data: the person is known only through <see cref="UserIdentity"/> (ADR 007, section 3).
/// Deleting the row cascades to its identities, sessions, results and seen questions.
/// </summary>
public sealed class User
{
    public User(Guid id, DateTimeOffset createdAt)
    {
        Id = id;
        Role = UserRoles.User;
        CreatedAt = createdAt;
        LastSeenAt = createdAt;
    }

    public Guid Id { get; private set; }

    /// <summary>One of <see cref="UserRoles.All"/>.</summary>
    public string Role { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>Records a sign-in; the privacy page promises the date of the last one (ADR 007, section 7).</summary>
    public void MarkSignedIn(DateTimeOffset at)
    {
        LastSeenAt = at;
    }
}
