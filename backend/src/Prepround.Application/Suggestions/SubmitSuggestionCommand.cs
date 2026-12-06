using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Suggestions;

/// <summary>
/// The body of <c>POST /api/suggestions</c> (spec 5.8). Everything is nullable so a missing field gets its own code
/// instead of a generic model-binding error; an <c>email</c> in the body has no property here and is ignored.
/// </summary>
/// <param name="Credential">A fresh Google ID token: the only source of the email (ADR 009, section 4).</param>
public sealed record SubmitSuggestionRequest(
    string? Credential,
    string? TopicId,
    string? LevelId,
    string? Language,
    string? Text,
    string? Code,
    IReadOnlyList<SuggestionOptionRequest?>? Options,
    string? Explanation,
    string? SourceUrl,
    bool? Consent);

public sealed record SuggestionOptionRequest(string? Text, bool IsCorrect);

/// <summary><c>POST /api/suggestions</c> from the signed-in user.</summary>
public sealed record SubmitSuggestionCommand(Guid UserId, SubmitSuggestionRequest Request) : ICommand<SubmittedSuggestion>;

/// <param name="Status">Always pending for a new suggestion.</param>
public sealed record SubmittedSuggestion(Guid Id, string Status, DateTimeOffset CreatedAt);
