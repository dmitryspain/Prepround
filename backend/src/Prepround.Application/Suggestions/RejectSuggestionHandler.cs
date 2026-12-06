using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Suggestions;

/// <summary>pending | approved → rejected with a reason and an optional note, then the letter "rejected".</summary>
public sealed class RejectSuggestionHandler : ICommandHandler<RejectSuggestionCommand, SuggestionTransition>
{
    private readonly ISuggestionRepository _repository;
    private readonly SuggestionMailer _mailer;
    private readonly TimeProvider _timeProvider;

    public RejectSuggestionHandler(ISuggestionRepository repository, SuggestionMailer mailer, TimeProvider timeProvider)
    {
        _repository = repository;
        _mailer = mailer;
        _timeProvider = timeProvider;
    }

    public async Task<Result<SuggestionTransition>> Handle(RejectSuggestionCommand command, CancellationToken cancellationToken)
    {
        var note = command.Request.Note?.Trim();
        if (string.IsNullOrEmpty(note))
        {
            note = null;
        }

        if (note?.Length > SuggestionLimits.MaxReviewNoteLength)
        {
            return Result.Failure<SuggestionTransition>(SuggestionReviewErrors.InvalidNote);
        }

        // The state machine checks the transition first, then the reason (InvalidReason).
        var reason = command.Request.Reason?.Trim() ?? string.Empty;
        var now = _timeProvider.GetUtcNow();
        var updated = await _repository.UpdateAsync(
            command.Id, suggestion => suggestion.Reject(reason, note, now), cancellationToken);
        if (updated.IsFailure)
        {
            return Result.Failure<SuggestionTransition>(updated.Error);
        }

        return new SuggestionTransition(updated.Value.Status, await _mailer.SendOwedAsync(updated.Value, cancellationToken));
    }
}
