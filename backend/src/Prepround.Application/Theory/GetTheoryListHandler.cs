using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Content;
using Prepround.Domain.Shared;

namespace Prepround.Application.Theory;

/// <summary>
/// The list of spec 5.10. An article without a text in the language of the request is left out rather than shown in
/// the base language (ADR 010).
/// </summary>
public sealed class GetTheoryListHandler : IQueryHandler<GetTheoryListQuery, TheoryListResponse>
{
    private readonly ITheoryReadRepository _repository;

    public GetTheoryListHandler(ITheoryReadRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<TheoryListResponse>> Handle(GetTheoryListQuery query, CancellationToken cancellationToken)
    {
        var language = RequestLanguage.Resolve(query.Language);
        if (language.IsFailure)
        {
            return Result.Failure<TheoryListResponse>(language.Error);
        }

        var texts = await _repository.GetActiveAsync(language.Value, cancellationToken);

        // Ordinal and in memory, away from database collations; the client groups by topic itself.
        var articles = texts
            .OrderBy(text => text.Article.FieldId, StringComparer.Ordinal)
            .ThenBy(text => text.Article.TopicId, StringComparer.Ordinal)
            .ThenBy(text => text.Article.Order)
            .ThenBy(text => text.Article.Id, StringComparer.Ordinal)
            .Select(TheoryMapping.ToSummary)
            .ToList();

        return new TheoryListResponse(articles);
    }
}
