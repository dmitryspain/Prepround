using Prepround.Domain.Catalog;

namespace Prepround.Application.Theory;

/// <summary>Read side of the theory articles. The implementation lives in Infrastructure, so Application stays free of EF Core.</summary>
public interface ITheoryReadRepository
{
    /// <summary>
    /// Active articles of active topics that have a text in <paramref name="language"/>, untracked, in no particular
    /// order. An inactive article keeps its text rows, so they are read only through the article (ADR 010).
    /// </summary>
    Task<IReadOnlyList<TheoryArticleText>> GetActiveAsync(string language, CancellationToken cancellationToken);

    /// <summary>The same rule for one id; null when the article is unknown, inactive, under an inactive topic or not in the language.</summary>
    Task<TheoryArticleText?> FindActiveAsync(string articleId, string language, CancellationToken cancellationToken);
}

/// <summary>An article with its text in the language of the request.</summary>
public sealed record TheoryArticleText(TheoryArticle Article, TheoryArticleContent Content);
