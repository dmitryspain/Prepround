using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Suggestions;

/// <summary><c>POST /api/admin/suggestions/{id}/approve</c> (spec 5.9).</summary>
public sealed record ApproveSuggestionCommand(Guid Id) : ICommand<SuggestionTransition>;

/// <summary>Body of <c>POST /api/admin/suggestions/{id}/reject</c>; nullable, so a missing field gets its own code.</summary>
public sealed record RejectSuggestionRequest(string? Reason, string? Note);

/// <summary><c>POST /api/admin/suggestions/{id}/reject</c> (spec 5.9).</summary>
public sealed record RejectSuggestionCommand(Guid Id, RejectSuggestionRequest Request) : ICommand<SuggestionTransition>;

/// <summary>Body of <c>POST /api/admin/suggestions/{id}/publish</c>.</summary>
public sealed record PublishSuggestionRequest(string? QuestionId);

/// <summary><c>POST /api/admin/suggestions/{id}/publish</c> (spec 5.9).</summary>
public sealed record PublishSuggestionCommand(Guid Id, PublishSuggestionRequest Request) : ICommand<SuggestionTransition>;

/// <summary><c>POST /api/admin/suggestions/{id}/notify</c>: the letter that is still owed (spec 5.9).</summary>
public sealed record NotifySuggestionCommand(Guid Id) : ICommand<SuggestionTransition>;

/// <param name="Status">The status after the request.</param>
/// <param name="MailSent">False when the letter did not go out; it stays owed (<c>mailPending</c>).</param>
public sealed record SuggestionTransition(string Status, bool MailSent);
