namespace Prepround.Infrastructure.Auth;

/// <summary>Who moderates suggestions (ADR 009, section 5), from configuration.</summary>
/// <param name="GoogleSubjects">
/// Google <c>sub</c> of the admins. Not in git (a personal identifier) and not in the database: a Render variable
/// <c>Admin__GoogleSubjects__0</c> sets it. Empty means nobody is an admin.
/// </param>
/// <param name="ApiKeySha256">
/// SHA-256 of the machine key sent in <c>X-Admin-Key</c> (ADR 009, section 5); only the hash is configured, the key
/// itself stays with the main session. Null (empty or malformed setting) means no machine access.
/// </param>
public sealed record AdminSettings(IReadOnlyList<string> GoogleSubjects, byte[]? ApiKeySha256)
{
    public const string GoogleSubjectsKey = "Admin:GoogleSubjects";

    public const string ApiKeySha256Key = "Admin:ApiKeySha256";
}
