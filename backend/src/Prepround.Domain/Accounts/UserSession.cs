namespace Prepround.Domain.Accounts;

/// <summary>
/// A sign-in on one device. Only the SHA-256 of the opaque token is stored, so a leaked table gives no working
/// tokens, and deleting the row signs the device out (ADR 007, section 2).
/// </summary>
public sealed class UserSession
{
    public UserSession(
        Guid id, Guid userId, byte[] tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Id = id;
        UserId = userId;
        TokenHash = tokenHash;
        CreatedAt = createdAt;
        LastUsedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public byte[] TokenHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastUsedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }
}
