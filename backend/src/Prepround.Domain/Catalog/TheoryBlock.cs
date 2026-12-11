namespace Prepround.Domain.Catalog;

/// <summary>
/// A block of a theory section in one language. Only the values of its type are set, the rest stay null, so the
/// stored JSON carries just them: <c>{type, text}</c>, <c>{type, kind, text}</c>, <c>{type, lang, source}</c>,
/// <c>{type, items}</c> (ADR 010). Equal by value, the list included.
/// </summary>
/// <param name="Type">heading, paragraph, code, list or callout; the validator has already checked it.</param>
public sealed record TheoryBlock(
    string Type,
    string? Text = null,
    string? Kind = null,
    string? Lang = null,
    string? Source = null,
    IReadOnlyList<string>? Items = null)
{
    public bool Equals(TheoryBlock? other) =>
        other is not null
        && Type == other.Type
        && Text == other.Text
        && Kind == other.Kind
        && Lang == other.Lang
        && Source == other.Source
        && (Items is null ? other.Items is null : other.Items is not null && Items.SequenceEqual(other.Items));

    public override int GetHashCode() => HashCode.Combine(Type, Text, Kind, Lang, Source, Items?.Count);
}
