using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

public sealed class GetMeHandler : IQueryHandler<GetMeQuery, MeResponse>
{
    private readonly IAccountRepository _repository;
    private readonly IAdminAccess _adminAccess;

    public GetMeHandler(IAccountRepository repository, IAdminAccess adminAccess)
    {
        _repository = repository;
        _adminAccess = adminAccess;
    }

    public async Task<Result<MeResponse>> Handle(GetMeQuery query, CancellationToken cancellationToken)
    {
        var summary = await _repository.GetSummaryAsync(query.UserId, cancellationToken);
        if (summary is null)
        {
            return Result.Failure<MeResponse>(AuthErrors.AccountNotFound);
        }

        var isAdmin = await _adminAccess.IsAdminAsync(query.UserId, cancellationToken);
        return new MeResponse(summary.CreatedAt, summary.Provider, isAdmin);
    }
}
