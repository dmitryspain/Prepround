using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

public sealed class DeleteAccountHandler : ICommandHandler<DeleteAccountCommand, bool>
{
    private readonly IAccountRepository _repository;

    public DeleteAccountHandler(IAccountRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<bool>> Handle(DeleteAccountCommand command, CancellationToken cancellationToken) =>
        await _repository.DeleteUserAsync(command.UserId, cancellationToken);
}
