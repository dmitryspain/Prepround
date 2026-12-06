namespace Prepround.Application.Suggestions;

/// <summary>
/// Bounds of a suggestion (ADR 009, section 2), with room above the existing content. The two pending limits are
/// only defaults: <see cref="SuggestionSettings"/> takes them from configuration.
/// </summary>
public static class SuggestionLimits
{
    /// <summary>Body of <c>POST /api/suggestions</c>; the fields below plus a credential fit with a wide margin.</summary>
    public const long MaxRequestBodySize = 32 * 1024;

    public const int MinTextLength = 10;

    public const int MaxTextLength = 600;

    public const int MaxCodeLength = 2000;

    public const int OptionCount = 4;

    public const int MinOptionLength = 1;

    public const int MaxOptionLength = 300;

    /// <summary>One correct option makes a single-choice question, two or three a multiple-choice one.</summary>
    public const int MinCorrectCount = 1;

    public const int MaxCorrectCount = 3;

    public const int MaxExplanationLength = 1500;

    public const int MaxSourceUrlLength = 500;

    /// <summary>The optional note sent with a rejection (spec 5.9).</summary>
    public const int MaxReviewNoteLength = 500;

    /// <summary>One page of the moderation list (spec 5.9).</summary>
    public const int MaxAdminListSize = 200;

    public const int DefaultMaxPendingPerUser = 3;

    /// <summary>Guards Neon Free and the owner's time.</summary>
    public const int DefaultMaxPendingTotal = 100;
}
