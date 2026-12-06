using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Suggestions;

/// <summary>pending → approved, then the letter "approved" (ADR 009, section 6).</summary>
public sealed class ApproveSuggestionHandler : ICommandHandler<ApproveSuggestionCommand, SuggestionTransition>
{
    private readonly ISuggestionRepository _repository;
    private readonly SuggestionMailer _mailer;
    private readonly TimeProvider _timeProvider;

    public ApproveSuggestionHandler(ISuggestionRepository repository, SuggestionMailer mailer, TimeProvider timeProvider)
    {
        _repository = repository;
        _mailer = mailer;
        _timeProvider = timeProvider;
    }

    public async Task<Result<SuggestionTransition>> Handle(ApproveSuggestionCommand command, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var updated = await _repository.UpdateAsync(command.Id, suggestion => suggestion.Approve(now), cancellationToken);
        if (updated.IsFailure)
        {
            return Result.Failure<SuggestionTransition>(updated.Error);
        }

        return new SuggestionTransition(updated.Value.Status, await _mailer.SendOwedAsync(updated.Value, cancellationToken));
    }
}
