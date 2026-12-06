using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

public sealed class ListAdminSuggestionsHandler : IQueryHandler<ListAdminSuggestionsQuery, AdminSuggestionList>
{
    private readonly ISuggestionRepository _repository;

    public ListAdminSuggestionsHandler(ISuggestionRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<AdminSuggestionList>> Handle(ListAdminSuggestionsQuery query, CancellationToken cancellationToken)
    {
        var status = query.Status ?? SuggestionStatuses.Pending;
        if (!SuggestionStatuses.All.Contains(status))
        {
            return Result.Failure<AdminSuggestionList>(SuggestionReviewErrors.InvalidStatus);
        }

        var suggestions = await _repository.ListByStatusAsync(
            status, SuggestionLimits.MaxAdminListSize, cancellationToken);
        return new AdminSuggestionList(suggestions.Select(ToAdmin).ToList());
    }

    private static AdminSuggestion ToAdmin(QuestionSuggestion suggestion) => new(
        suggestion.Id,
        suggestion.CreatedAt,
        suggestion.Status,
        suggestion.TopicId,
        suggestion.LevelId,
        suggestion.Language,
        suggestion.Payload.Text,
        suggestion.Payload.Code,
        suggestion.Payload.Options,
        suggestion.Payload.Explanation,
        suggestion.Payload.SourceUrl,
        suggestion.RejectReason,
        suggestion.ReviewNote,
        suggestion.PublishedQuestionId,
        suggestion.ReviewedAt,
        suggestion.PublishedAt,
        suggestion.MailPending);
}
