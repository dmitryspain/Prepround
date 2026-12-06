using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>
/// approved → published, then the letter "published". Only once the question is active in the catalog: the letter
/// must not point at a question the site does not show yet (ADR 009, section 6).
/// </summary>
public sealed class PublishSuggestionHandler : ICommandHandler<PublishSuggestionCommand, SuggestionTransition>
{
    private readonly ISuggestionRepository _repository;
    private readonly SuggestionMailer _mailer;
    private readonly TimeProvider _timeProvider;

    public PublishSuggestionHandler(ISuggestionRepository repository, SuggestionMailer mailer, TimeProvider timeProvider)
    {
        _repository = repository;
        _mailer = mailer;
        _timeProvider = timeProvider;
    }

    public async Task<Result<SuggestionTransition>> Handle(PublishSuggestionCommand command, CancellationToken cancellationToken)
    {
        var questionId = command.Request.QuestionId?.Trim() ?? string.Empty;
        var isActive = questionId.Length > 0 && await _repository.IsActiveQuestionAsync(questionId, cancellationToken);
        var now = _timeProvider.GetUtcNow();

        // A suggestion that cannot be published at all reports the transition, not the question.
        var updated = await _repository.UpdateAsync(
            command.Id,
            suggestion => suggestion.Status == SuggestionStatuses.Approved && !isActive
                ? Result.Failure(SuggestionReviewErrors.QuestionNotPublished)
                : suggestion.Publish(questionId, now),
            cancellationToken);
        if (updated.IsFailure)
        {
            return Result.Failure<SuggestionTransition>(updated.Error);
        }

        return new SuggestionTransition(updated.Value.Status, await _mailer.SendOwedAsync(updated.Value, cancellationToken));
    }
}
