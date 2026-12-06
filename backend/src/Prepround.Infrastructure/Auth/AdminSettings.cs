namespace Prepround.Infrastructure.Auth;

/// <summary>Who moderates suggestions (ADR 009, section 5), from configuration.</summary>
/// <param name="GoogleSubjects">
/// Google <c>sub</c> of the admins. Not in git (a personal identifier) and not in the database: a Render variable
/// <c>Admin__GoogleSubjects__0</c> sets it. Empty means nobody is an admin.
/// </param>
public sealed record AdminSettings(IReadOnlyList<string> GoogleSubjects)
{
    public const string GoogleSubjectsKey = "Admin:GoogleSubjects";
}
