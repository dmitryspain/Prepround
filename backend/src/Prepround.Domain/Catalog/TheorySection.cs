namespace Prepround.Domain.Catalog;

/// <summary>A section of a theory article in one language. Equal by value, lists included.</summary>
/// <param name="LevelId">Id from the field's level scale; sections go by rank, never descending.</param>
/// <param name="Interview">What is asked about the section at an interview.</param>
public sealed record TheorySection(
    string Id,
    string LevelId,
    string Title,
    IReadOnlyList<TheoryBlock> Blocks,
    IReadOnlyList<string> Interview)
{
    public bool Equals(TheorySection? other) =>
        other is not null
        && Id == other.Id
        && LevelId == other.LevelId
        && Title == other.Title
        && Blocks.SequenceEqual(other.Blocks)
        && Interview.SequenceEqual(other.Interview);

    public override int GetHashCode() => HashCode.Combine(Id, LevelId, Title, Blocks.Count, Interview.Count);
}
