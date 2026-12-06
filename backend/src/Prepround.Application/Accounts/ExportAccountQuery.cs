using System.Text.Json;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Accounts;

/// <summary><c>GET /api/me/export</c>: everything the server keeps about the user (ADR 007, section 7; GDPR art. 15, 20).</summary>
public sealed record ExportAccountQuery(Guid UserId) : IQuery<AccountExport>;

/// <param name="Provider">One of <see cref="Domain.Accounts.IdentityProviders"/>.</param>
public sealed record AccountExport(
    DateTimeOffset CreatedAt,
    string Provider,
    IReadOnlyList<ExportedResult> Results,
    IReadOnlyList<string> SeenQuestionIds,
    IReadOnlyList<ExportedSuggestion> Suggestions);

/// <param name="Id">The device history id the result was saved under (<c>ClientId</c>), not the database id.</param>
/// <param name="Setup">Stored JSON as is.</param>
/// <param name="Topics">Stored JSON as is.</param>
/// <param name="Answers">Stored JSON as is.</param>
public sealed record ExportedResult(
    long Id,
    DateTimeOffset FinishedAt,
    string FieldId,
    JsonElement Setup,
    int Correct,
    int Total,
    int Percent,
    long ElapsedMs,
    JsonElement Topics,
    JsonElement Answers);

/// <summary>
/// A suggestion of the user: the fields of the admin list (spec 5.9) plus the email it keeps (ADR 009, section 4);
/// oldest first in the export.
/// </summary>
/// <param name="MailPending">The status whose letter is still owed, or null.</param>
/// <param name="Email">Null once the last letter was sent and the address deleted.</param>
public sealed record ExportedSuggestion(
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
    string? MailPending,
    string? Email);
