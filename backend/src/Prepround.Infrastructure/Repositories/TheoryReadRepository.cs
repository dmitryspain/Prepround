using Microsoft.EntityFrameworkCore;
using Prepround.Application.Theory;

namespace Prepround.Infrastructure.Repositories;

public sealed class TheoryReadRepository : ITheoryReadRepository
{
    private readonly PreproundContext _context;

    public TheoryReadRepository(PreproundContext context)
    {
        _context = context;
    }

    /// <summary>Untracked: nothing here is written back. Ordering is left to the handler, away from database collations.</summary>
    public async Task<IReadOnlyList<TheoryArticleText>> GetActiveAsync(string language, CancellationToken cancellationToken) =>
        await Available(language, articleId: null).ToListAsync(cancellationToken);

    public async Task<TheoryArticleText?> FindActiveAsync(
        string articleId,
        string language,
        CancellationToken cancellationToken) =>
        await Available(language, articleId).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Texts only through an active article of an active topic: the import keeps the text rows of a deactivated
    /// article, so a text row alone does not make an article available (ADR 010).
    /// </summary>
    /// <param name="articleId">Null for every article. Filtered before the projection, which EF cannot filter on.</param>
    private IQueryable<TheoryArticleText> Available(string language, string? articleId) =>
        from article in _context.TheoryArticles.AsNoTracking()
        join content in _context.TheoryArticleContents.AsNoTracking() on article.Id equals content.ArticleId
        where article.IsActive
              && (articleId == null || article.Id == articleId)
              && content.Language == language
              && _context.Topics.Any(topic =>
                  topic.IsActive && topic.FieldId == article.FieldId && topic.Id == article.TopicId)
        select new TheoryArticleText(article, content);
}
