using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>Retries the letter that is still owed, under the same idempotency key as the first try.</summary>
public sealed class NotifySuggestionHandler : ICommandHandler<NotifySuggestionCommand, SuggestionTransition>
{
    private readonly ISuggestionRepository _repository;
    private readonly SuggestionMailer _mailer;

    public NotifySuggestionHandler(ISuggestionRepository repository, SuggestionMailer mailer)
    {
        _repository = repository;
        _mailer = mailer;
    }

    public async Task<Result<SuggestionTransition>> Handle(NotifySuggestionCommand command, CancellationToken cancellationToken)
    {
        var suggestion = await _repository.FindAsync(command.Id, cancellationToken);
        if (suggestion is null)
        {
            return Result.Failure<SuggestionTransition>(SuggestionReviewErrors.NotFound);
        }

        // An anonymized suggestion has no email, so nothing is owed to anybody.
        if (!SuggestionMailer.OwesLetter(suggestion))
        {
            return Result.Failure<SuggestionTransition>(SuggestionErrors.NothingToNotify);
        }

        return new SuggestionTransition(suggestion.Status, await _mailer.SendOwedAsync(suggestion, cancellationToken));
    }
}
