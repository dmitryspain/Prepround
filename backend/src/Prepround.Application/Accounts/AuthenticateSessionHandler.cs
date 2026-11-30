using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

/// <summary>Hash → session → expiry check; extends a live session at most once per <see cref="SessionPolicy.TouchInterval"/>.</summary>
public sealed class AuthenticateSessionHandler : ICommandHandler<AuthenticateSessionCommand, AuthenticatedSession>
{
    private readonly IAccountRepository _repository;
    private readonly TimeProvider _timeProvider;

    public AuthenticateSessionHandler(IAccountRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public async Task<Result<AuthenticatedSession>> Handle(
        AuthenticateSessionCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.Token))
        {
            return Result.Failure<AuthenticatedSession>(AuthErrors.InvalidSession);
        }

        var session = await _repository.FindSessionAsync(SessionPolicy.HashToken(command.Token), cancellationToken);
        var now = _timeProvider.GetUtcNow();
        if (session is null || session.ExpiresAt <= now)
        {
            return Result.Failure<AuthenticatedSession>(AuthErrors.InvalidSession);
        }

        if (now - session.LastUsedAt >= SessionPolicy.TouchInterval)
        {
            await _repository.TouchSessionAsync(session.Id, now, now + SessionPolicy.Lifetime, cancellationToken);
        }

        return new AuthenticatedSession(session.UserId, session.Id);
    }
}
