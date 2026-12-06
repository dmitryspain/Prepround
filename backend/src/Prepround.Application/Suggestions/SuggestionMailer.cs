using Prepround.Application.Abstractions;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>
/// Sends the letter a suggestion is owed and records it (ADR 009, sections 6 and 7). Runs after the transition is
/// saved: a failed letter keeps <see cref="QuestionSuggestion.MailPending"/> for <c>/notify</c> instead of undoing it.
/// </summary>
public sealed class SuggestionMailer
{
    private readonly ISuggestionRepository _repository;
    private readonly ISuggestionMailComposer _composer;
    private readonly IEmailSender _sender;

    public SuggestionMailer(ISuggestionRepository repository, ISuggestionMailComposer composer, IEmailSender sender)
    {
        _repository = repository;
        _composer = composer;
        _sender = sender;
    }

    /// <summary>Whether a letter is owed and there is still someone to send it to.</summary>
    public static bool OwesLetter(QuestionSuggestion suggestion) =>
        suggestion is { MailPending: not null, Email: not null };

    /// <returns>True when the owed letter went out; false when none is owed or sending failed.</returns>
    public async Task<bool> SendOwedAsync(QuestionSuggestion suggestion, CancellationToken cancellationToken)
    {
        if (suggestion is not { MailPending: { } status, Email: { } email })
        {
            return false;
        }

        var message = await _composer.ComposeAsync(suggestion, email, cancellationToken);

        // One key per letter: a repeated /notify for the same status is not delivered twice (ADR 009, section 7).
        var sent = await _sender.SendAsync(message, $"{suggestion.Id}:{status}", cancellationToken);
        if (sent.IsFailure)
        {
            return false;
        }

        // Only if the same letter is still owed: a moderator may have moved the suggestion on meanwhile, and its new
        // letter must stay pending. The letter went out either way.
        await _repository.UpdateAsync(
            suggestion.Id,
            current => current.MailPending == status
                ? current.MarkMailSent()
                : Result.Failure(SuggestionErrors.NothingToNotify),
            cancellationToken);
        return true;
    }
}
