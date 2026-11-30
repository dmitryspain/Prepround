using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.History;

public sealed class ClearHistoryHandler : ICommandHandler<ClearHistoryCommand, bool>
{
    private readonly IHistoryRepository _repository;

    public ClearHistoryHandler(IHistoryRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<bool>> Handle(ClearHistoryCommand command, CancellationToken cancellationToken)
    {
        await _repository.ClearAsync(command.UserId, cancellationToken);
        return true;
    }
}
