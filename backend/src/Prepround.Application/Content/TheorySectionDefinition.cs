namespace Prepround.Application.Content;

/// <summary>
/// One section of a theory article. The level stays a raw string, so the validator reports a value outside the
/// field's scale instead of the reader failing on it.
/// </summary>
/// <param name="Interview">Questions asked about the section at an interview; rule 17 wants 1–5 of them.</param>
public sealed record TheorySectionDefinition(
    string Id,
    string LevelId,
    string Title,
    IReadOnlyList<TheoryBlockDefinition> Blocks,
    IReadOnlyList<string> Interview)
{
    public TranslatedTexts TitleTranslations { get; init; } = TranslatedTexts.None;

    /// <summary>
    /// <c>interview_L</c> per translation language, in the base order. A key that is present with an empty list
    /// stays, for rule 20 to report.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> InterviewTranslations { get; init; } =
        TheoryBlockDefinition.NoLists;
}
