using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.History;

public sealed class GetHistoryHandler : IQueryHandler<GetHistoryQuery, HistoryListResponse>
{
    private readonly IHistoryRepository _repository;

    public GetHistoryHandler(IHistoryRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<HistoryListResponse>> Handle(GetHistoryQuery query, CancellationToken cancellationToken)
    {
        var summaries = await _repository.GetSummariesAsync(query.UserId, cancellationToken);

        return new HistoryListResponse(summaries
            .Select(summary => new HistorySummaryResponse(
                summary.ClientId,
                summary.FinishedAt,
                HistoryJson.Deserialize<HistorySetup>(summary.Setup),
                summary.Correct,
                summary.Total,
                summary.Percent,
                summary.ElapsedMs,
                HistoryJson.Deserialize<List<HistoryTopicScore>>(summary.Topics)))
            .ToList());
    }
}
