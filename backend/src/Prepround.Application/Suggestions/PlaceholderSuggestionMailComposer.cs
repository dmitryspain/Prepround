using Prepround.Application.Abstractions;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>Fixed text until the real letters exist (PRP-076); names only the status, never the person's text.</summary>
public sealed class PlaceholderSuggestionMailComposer : ISuggestionMailComposer
{
    public Task<EmailMessage> ComposeAsync(QuestionSuggestion suggestion, string to, CancellationToken cancellationToken) =>
        Task.FromResult(new EmailMessage(
            to,
            $"Prepround: {suggestion.MailPending}",
            $"Prepround: {suggestion.MailPending}"));
}
