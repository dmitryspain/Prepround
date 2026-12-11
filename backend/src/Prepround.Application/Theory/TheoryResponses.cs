using System.Text.Json.Serialization;
using Prepround.Domain.Catalog;

namespace Prepround.Application.Theory;

/// <param name="Articles">Ordered by field, topic (ordinal), order and id (spec 5.10).</param>
public sealed record TheoryListResponse(IReadOnlyList<TheoryArticleSummaryResponse> Articles);

/// <param name="LevelIds">Levels of the sections in scale order, each once.</param>
/// <param name="ReadingMinutes">For the language of the request.</param>
/// <param name="UpdatedAt">Last change of the content in any language or of the sources (ADR 010).</param>
public sealed record TheoryArticleSummaryResponse(
    string Id,
    string FieldId,
    string TopicId,
    int Order,
    string Title,
    string Summary,
    IReadOnlyList<string> LevelIds,
    int ReadingMinutes,
    DateTimeOffset UpdatedAt);

/// <param name="Sections">In file order.</param>
/// <param name="Sources">In file order; do not depend on the language.</param>
public sealed record TheoryArticleResponse(
    string Id,
    string FieldId,
    string TopicId,
    int Order,
    string Title,
    string Summary,
    IReadOnlyList<string> LevelIds,
    int ReadingMinutes,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<TheorySectionResponse> Sections,
    IReadOnlyList<string> Sources);

public sealed record TheorySectionResponse(
    string Id,
    string LevelId,
    string Title,
    IReadOnlyList<TheoryBlockResponse> Blocks,
    IReadOnlyList<string> Interview);

/// <summary>
/// A block carries <see cref="Type"/> and only the values of its type: the others are left out of the JSON rather than
/// written as null (spec 5.10), so the client can tell the types apart by their fields too.
/// </summary>
public sealed record TheoryBlockResponse(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Lang,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Items)
{
    /// <summary>The stored block already has only its own values set (ADR 010), so they are copied as they are.</summary>
    public static TheoryBlockResponse From(TheoryBlock block) =>
        new(block.Type, block.Text, block.Kind, block.Lang, block.Source, block.Items);
}
