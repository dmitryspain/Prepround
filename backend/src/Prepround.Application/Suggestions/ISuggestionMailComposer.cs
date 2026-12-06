using Prepround.Application.Abstractions;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>The letter about a status change, in the language of the suggestion (ADR 009, section 6).</summary>
public interface ISuggestionMailComposer
{
    /// <summary>The letter owed for <see cref="QuestionSuggestion.MailPending"/>, to <paramref name="to"/>.</summary>
    Task<EmailMessage> ComposeAsync(QuestionSuggestion suggestion, string to, CancellationToken cancellationToken);
}
