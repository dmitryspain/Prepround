namespace Prepround.Application.Theory;

/// <summary>What the list and the article share (spec 5.10).</summary>
internal static class TheoryMapping
{
    /// <summary>
    /// The validator keeps sections in scale order, never descending (ADR 010), so the first appearance of each level
    /// is already the order of the scale and no level lookup is needed.
    /// </summary>
    public static IReadOnlyList<string> LevelIds(TheoryArticleText text) =>
        text.Content.Sections.Select(section => section.LevelId).Distinct(StringComparer.Ordinal).ToList();

    public static TheoryArticleSummaryResponse ToSummary(TheoryArticleText text) => new(
        text.Article.Id,
        text.Article.FieldId,
        text.Article.TopicId,
        text.Article.Order,
        text.Content.Title,
        text.Content.Summary,
        LevelIds(text),
        text.Content.ReadingMinutes,
        text.Article.UpdatedAt);
}
