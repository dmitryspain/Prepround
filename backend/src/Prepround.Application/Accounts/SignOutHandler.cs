using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

/// <summary>Deleting the row is the whole sign-out: the opaque token stops working at once (ADR 007, section 2).</summary>
public sealed class SignOutHandler : ICommandHandler<SignOutCommand, bool>
{
    private readonly IAccountRepository _repository;

    public SignOutHandler(IAccountRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<bool>> Handle(SignOutCommand command, CancellationToken cancellationToken) =>
        await _repository.DeleteSessionAsync(command.SessionId, cancellationToken);
}
