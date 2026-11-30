using System.Text.Json;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Accounts;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

public sealed class ExportAccountHandler : IQueryHandler<ExportAccountQuery, AccountExport>
{
    private readonly IAccountRepository _repository;

    public ExportAccountHandler(IAccountRepository repository)
    {
        _repository = repository;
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

        return new AccountExport(summary.CreatedAt, summary.Provider, results.Select(ToExported).ToList(), seen);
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

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
