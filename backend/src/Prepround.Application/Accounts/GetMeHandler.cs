using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

public sealed class GetMeHandler : IQueryHandler<GetMeQuery, MeResponse>
{
    private readonly IAccountRepository _repository;

    public GetMeHandler(IAccountRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<MeResponse>> Handle(GetMeQuery query, CancellationToken cancellationToken)
    {
        var summary = await _repository.GetSummaryAsync(query.UserId, cancellationToken);
        return summary is null
            ? Result.Failure<MeResponse>(AuthErrors.AccountNotFound)
            : new MeResponse(summary.CreatedAt, summary.Provider);
    }
}
