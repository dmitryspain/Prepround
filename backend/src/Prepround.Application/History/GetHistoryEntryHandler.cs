using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.History;

/// <summary>Only the user's own results: someone else's id answers the same as a missing one.</summary>
public sealed class GetHistoryEntryHandler : IQueryHandler<GetHistoryEntryQuery, HistoryEntryResponse>
{
    private readonly IHistoryRepository _repository;

    public GetHistoryEntryHandler(IHistoryRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<HistoryEntryResponse>> Handle(GetHistoryEntryQuery query, CancellationToken cancellationToken)
    {
        var result = await _repository.FindAsync(query.UserId, query.ClientId, cancellationToken);
        if (result is null)
        {
            return Result.Failure<HistoryEntryResponse>(HistoryErrors.NotFound(query.ClientId));
        }

        // Stored ids only, never looked up again: a question deactivated since then does not break the entry.
        return new HistoryEntryResponse(
            result.ClientId,
            result.FinishedAt,
            HistoryJson.Deserialize<HistorySetup>(result.Setup),
            result.Correct,
            result.Total,
            result.Percent,
            result.ElapsedMs,
            HistoryJson.Deserialize<List<HistoryTopicScore>>(result.Topics),
            HistoryJson.Deserialize<List<HistoryAnswer>>(result.Answers));
    }
}
