using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Content;
using Prepround.Domain.Shared;

namespace Prepround.Application.Theory;

/// <summary>
/// One article of spec 5.10. Unknown, inactive, under an inactive topic or without a text in the language of the
/// request all give <see cref="TheoryErrors.NotFoundCode"/>: there is no fallback to the base language (ADR 010).
/// </summary>
public sealed class GetTheoryArticleHandler : IQueryHandler<GetTheoryArticleQuery, TheoryArticleResponse>
{
    private readonly ITheoryReadRepository _repository;

    public GetTheoryArticleHandler(ITheoryReadRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<TheoryArticleResponse>> Handle(GetTheoryArticleQuery query, CancellationToken cancellationToken)
    {
        // First, as in every endpoint that takes ?lang=.
        var language = RequestLanguage.Resolve(query.Language);
        if (language.IsFailure)
        {
            return Result.Failure<TheoryArticleResponse>(language.Error);
        }

        var text = await _repository.FindActiveAsync(query.Id, language.Value, cancellationToken);
        if (text is null)
        {
            return Result.Failure<TheoryArticleResponse>(TheoryErrors.NotFound(query.Id, language.Value));
        }

        var (article, content) = text;
        return new TheoryArticleResponse(
            article.Id,
            article.FieldId,
            article.TopicId,
            article.Order,
            content.Title,
            content.Summary,
            TheoryMapping.LevelIds(text),
            content.ReadingMinutes,
            article.UpdatedAt,
            content.Sections
                .Select(section => new TheorySectionResponse(
                    section.Id,
                    section.LevelId,
                    section.Title,
                    section.Blocks.Select(TheoryBlockResponse.From).ToList(),
                    section.Interview))
                .ToList(),
            article.Sources);
    }
}
