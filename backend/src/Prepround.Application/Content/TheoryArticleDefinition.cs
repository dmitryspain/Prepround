using System.Collections.Frozen;

namespace Prepround.Application.Content;

/// <summary>
/// A theory article as written in <c>&lt;field&gt;/theory/&lt;id&gt;.yaml</c> (ADR 010). Read as is; rules 14–20
/// are the validator's, so a bad value here is reported instead of failing the reader.
/// </summary>
/// <param name="File">Path of the article file relative to the content root, with forward slashes; used in errors and for rule 14.</param>
/// <param name="Order">Position among the topic's articles; null when the key is absent or not an integer (the reader reports the latter).</param>
/// <param name="Sources">Null when the key is absent; an empty list means the key is present but empty. Both break rule 19.</param>
/// <param name="IsDraft">The article has not passed the fact check yet; import leaves it out unless drafts are included.</param>
public sealed record TheoryArticleDefinition(
    string File,
    string Id,
    string TopicId,
    int? Order,
    string Title,
    string Summary,
    IReadOnlyList<TheorySectionDefinition> Sections,
    IReadOnlyList<string>? Sources,
    bool IsDraft = false)
{
    public TranslatedTexts TitleTranslations { get; init; } = TranslatedTexts.None;

    public TranslatedTexts SummaryTranslations { get; init; } = TranslatedTexts.None;

    /// <summary>Translation languages marked <c>draft_L: true</c>: the article's text in them is not published yet.</summary>
    public IReadOnlySet<string> DraftLanguages { get; init; } = FrozenSet<string>.Empty;
}
