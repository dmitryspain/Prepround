using Prepround.Domain.Shared;

namespace Prepround.Application.Theory;

/// <summary>Errors of <c>/api/theory*</c> (spec 5.10).</summary>
public static class TheoryErrors
{
    public const string NotFoundCode = "Theory.NotFound";

    /// <summary>One code for unknown, inactive and untranslated articles: the client shows the same "no article" for each.</summary>
    public static Error NotFound(string id, string language) =>
        new(NotFoundCode, $"Статті «{id}» мовою «{language}» немає.");
}
