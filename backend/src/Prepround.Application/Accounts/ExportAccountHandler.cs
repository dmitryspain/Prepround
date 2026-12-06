using System.Text.Json;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Suggestions;
using Prepround.Domain.Accounts;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Accounts;

public sealed class ExportAccountHandler : IQueryHandler<ExportAccountQuery, AccountExport>
{
    private readonly IAccountRepository _repository;
    private readonly ISuggestionRepository _suggestions;

    public ExportAccountHandler(IAccountRepository repository, ISuggestionRepository suggestions)
    {
        _repository = repository;
        _suggestions = suggestions;
    }

    public async Task<Result<AccountExport>> Handle(ExportAccountQuery query, CancellationToken cancellationToken)
    {
        var summary = await _repository.GetSummaryAsync(query.UserId, cancellationToken);
        if (summary is null)
        {
            return Result.Failure<AccountExport>(AuthErrors.AccountNotFound);
        }

        var results = await _repository.GetResultsAsync(query.UserId, cancellationToken);
        var seen = await _repository.GetSeenQuestionIdsAsync(query.UserId, cancellationToken);
        var suggestions = await _suggestions.GetByUserAsync(query.UserId, cancellationToken);

        return new AccountExport(
            summary.CreatedAt,
            summary.Provider,
            results.Select(ToExported).ToList(),
            seen,
            suggestions.Select(ToExported).ToList());
    }

    /// <summary>The jsonb columns go out as nested JSON, not as strings with escaped JSON inside.</summary>
    private static ExportedResult ToExported(TestResult result) => new(
        result.ClientId,
        result.FinishedAt,
        result.FieldId,
        ParseJson(result.Setup),
        result.Correct,
        result.Total,
        result.Percent,
        result.ElapsedMs,
        ParseJson(result.Topics),
        ParseJson(result.Answers));

    private static ExportedSuggestion ToExported(QuestionSuggestion suggestion) => new(
        suggestion.Id,
        suggestion.CreatedAt,
        suggestion.Status,
        suggestion.TopicId,
        suggestion.LevelId,
        suggestion.Language,
        suggestion.Payload.Text,
        suggestion.Payload.Code,
        suggestion.Payload.Options,
        suggestion.Payload.Explanation,
        suggestion.Payload.SourceUrl,
        suggestion.RejectReason,
        suggestion.ReviewNote,
        suggestion.PublishedQuestionId,
        suggestion.ReviewedAt,
        suggestion.PublishedAt,
        suggestion.MailPending,
        suggestion.Email);

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
