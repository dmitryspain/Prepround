using System.Collections.Frozen;

namespace Prepround.Application.Content;

/// <summary>
/// One block of a theory section (ADR 010). Which keys a block has depends on its type, and the reader rejects keys
/// of another type, so the properties the type does not use stay empty. The type stays a raw string, so the
/// validator reports an unknown one.
/// </summary>
/// <param name="Text">Text of a heading, paragraph or callout.</param>
/// <param name="Kind">Kind of a callout.</param>
/// <param name="Lang">Language of a code block.</param>
/// <param name="Source">Code of a code block; shared by every language, so it has no translations.</param>
/// <param name="Items">Points of a list.</param>
public sealed record TheoryBlockDefinition(
    string Type,
    string Text,
    string Kind,
    string Lang,
    string Source,
    IReadOnlyList<string> Items)
{
    /// <summary>No translated lists.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoLists =
        FrozenDictionary<string, IReadOnlyList<string>>.Empty;

    public TranslatedTexts TextTranslations { get; init; } = TranslatedTexts.None;

    /// <summary><c>items_L</c> per translation language, in the base order.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ItemsTranslations { get; init; } = NoLists;
}
