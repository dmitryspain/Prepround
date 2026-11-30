namespace Prepround.Domain.Accounts;

/// <summary>Access roles of a <see cref="User"/> (ADR 007, section 3). Not catalog data: they gate what the API allows.</summary>
/// <remarks>Only stored for now; the owner sets <see cref="Admin"/> with SQL.</remarks>
public static class UserRoles
{
    public const string User = "user";

    public const string Moderator = "moderator";

    public const string Admin = "admin";

    /// <summary>Every allowed value; the database check constraint is built from this list.</summary>
    public static readonly IReadOnlyList<string> All = [User, Moderator, Admin];
}
