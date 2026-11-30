using System.Text.Json;
using Prepround.Application.Abstractions.Messaging;

namespace Prepround.Application.Accounts;

/// <summary><c>GET /api/me/export</c>: everything the server keeps about the user (ADR 007, section 7; GDPR art. 15, 20).</summary>
public sealed record ExportAccountQuery(Guid UserId) : IQuery<AccountExport>;

/// <param name="Provider">One of <see cref="Domain.Accounts.IdentityProviders"/>.</param>
public sealed record AccountExport(
    DateTimeOffset CreatedAt,
    string Provider,
    IReadOnlyList<ExportedResult> Results,
    IReadOnlyList<string> SeenQuestionIds);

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
