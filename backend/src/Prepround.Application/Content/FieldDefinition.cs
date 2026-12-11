namespace Prepround.Application.Content;

/// <summary>
/// A field read from <c>&lt;field&gt;/field.yaml</c> together with its topic and theory files.
/// Levels are ordered from the lowest to the highest: the position is the rank (ADR 002).
/// </summary>
/// <param name="File">Path of field.yaml relative to the content root, with forward slashes; used in errors and for rule 3.</param>
public sealed record FieldDefinition(
    string File,
    string Id,
    string Title,
    IReadOnlyList<LevelDefinition> Levels,
    IReadOnlyList<DirectionDefinition> Directions,
    IReadOnlyList<TopicDefinition> Topics)
{
    public TranslatedTexts TitleTranslations { get; init; } = TranslatedTexts.None;

    /// <summary>Articles from <c>&lt;field&gt;/theory/*.yaml</c> (ADR 010), in file name order.</summary>
    public IReadOnlyList<TheoryArticleDefinition> TheoryArticles { get; init; } = [];
}
