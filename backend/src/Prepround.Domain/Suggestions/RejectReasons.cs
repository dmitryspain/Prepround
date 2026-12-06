namespace Prepround.Domain.Suggestions;

/// <summary>Why a suggestion was rejected; the letter names the reason (ADR 009, section 6).</summary>
public static class RejectReasons
{
    public const string Duplicate = "duplicate";

    public const string Incorrect = "incorrect";

    public const string Unclear = "unclear";

    public const string OffTopic = "off-topic";

    public const string Other = "other";

    /// <summary>Every allowed value; the database check constraint is built from this list.</summary>
    public static readonly IReadOnlyList<string> All = [Duplicate, Incorrect, Unclear, OffTopic, Other];
}
