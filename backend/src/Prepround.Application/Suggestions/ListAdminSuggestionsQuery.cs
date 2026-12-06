using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary><c>GET /api/admin/suggestions</c> (spec 5.9).</summary>
/// <param name="Status">One of <see cref="SuggestionStatuses.All"/>; null means pending.</param>
public sealed record ListAdminSuggestionsQuery(string? Status) : IQuery<AdminSuggestionList>;

public sealed record AdminSuggestionList(IReadOnlyList<AdminSuggestion> Suggestions);

/// <summary>
/// A suggestion as moderators see it: the fields of the export (PRP-074) without the email, which only the letters
/// need (ADR 009, section 4).
/// </summary>
/// <param name="MailPending">The status whose letter is still owed, or null.</param>
public sealed record AdminSuggestion(
    Guid Id,
    DateTimeOffset CreatedAt,
    string Status,
    string TopicId,
    string LevelId,
    string Language,
    string Text,
    string? Code,
    IReadOnlyList<SuggestionOption> Options,
    string? Explanation,
    string? SourceUrl,
    string? RejectReason,
    string? ReviewNote,
    string? PublishedQuestionId,
    DateTimeOffset? ReviewedAt,
    DateTimeOffset? PublishedAt,
    string? MailPending);
