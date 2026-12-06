namespace Prepround.Application.Suggestions;

/// <summary>
/// Pending limits from configuration (ADR 009, section 2): a Render variable raises them without a new build.
/// The limits are soft: two requests at once may pass one over.
/// </summary>
/// <param name="MaxPendingPerUser">Pending suggestions one person may have; reaching it gives <c>TooManyPending</c>.</param>
/// <param name="MaxPendingTotal">Pending suggestions in the whole queue; reaching it gives <c>QueueFull</c>.</param>
public sealed record SuggestionSettings(int MaxPendingPerUser, int MaxPendingTotal)
{
    public const string MaxPendingPerUserKey = "Suggestions:MaxPendingPerUser";

    public const string MaxPendingTotalKey = "Suggestions:MaxPendingTotal";
}
