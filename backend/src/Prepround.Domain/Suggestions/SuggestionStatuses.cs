namespace Prepround.Domain.Suggestions;

/// <summary>Moderation states of a <see cref="QuestionSuggestion"/> (ADR 009, section 6).</summary>
public static class SuggestionStatuses
{
    public const string Pending = "pending";

    public const string Approved = "approved";

    public const string Rejected = "rejected";

    public const string Published = "published";

    /// <summary>Every allowed value; the database check constraints are built from this list.</summary>
    public static readonly IReadOnlyList<string> All = [Pending, Approved, Rejected, Published];
}
