namespace Prepround.Domain.Accounts;

/// <summary>
/// A sign-in method of a <see cref="User"/>: the provider and the provider's stable account id, e.g. Google's
/// <c>sub</c>, never a contact address that can change (ADR 007, section 2). A separate table lets more providers join without moving data.
/// </summary>
public sealed class UserIdentity
{
    public UserIdentity(string provider, string subject, Guid userId, DateTimeOffset createdAt)
    {
        Provider = provider;
        Subject = subject;
        UserId = userId;
        CreatedAt = createdAt;
    }

    public string Provider { get; private set; }

    public string Subject { get; private set; }

    public Guid UserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
