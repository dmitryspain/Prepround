using Prepround.Application.Abstractions.Messaging;
using Prepround.Domain.Accounts;
using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

/// <summary>
/// Verifies the Google ID token, finds or creates the user by Google's <c>sub</c> and opens a new session
/// (ADR 007, section 2). The user is identified by <c>sub</c> only: email can change and is never stored.
/// </summary>
public sealed class SignInWithGoogleHandler : ICommandHandler<SignInWithGoogleCommand, SignInResponse>
{
    private readonly IGoogleIdTokenVerifier _verifier;
    private readonly IAccountRepository _repository;
    private readonly ISessionTokenFactory _tokenFactory;
    private readonly TimeProvider _timeProvider;

    public SignInWithGoogleHandler(
        IGoogleIdTokenVerifier verifier,
        IAccountRepository repository,
        ISessionTokenFactory tokenFactory,
        TimeProvider timeProvider)
    {
        _verifier = verifier;
        _repository = repository;
        _tokenFactory = tokenFactory;
        _timeProvider = timeProvider;
    }

    public async Task<Result<SignInResponse>> Handle(SignInWithGoogleCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Credential))
        {
            return Result.Failure<SignInResponse>(AuthErrors.CredentialRequired);
        }

        var subject = await _verifier.VerifyAsync(command.Credential, cancellationToken);
        if (subject.IsFailure)
        {
            return Result.Failure<SignInResponse>(subject.Error);
        }

        var now = _timeProvider.GetUtcNow();
        var user = await _repository.FindUserByIdentityAsync(IdentityProviders.Google, subject.Value, cancellationToken);
        if (user is null)
        {
            // Version 7: time-ordered ids keep the primary key index compact.
            user = new User(Guid.CreateVersion7(now), now);
            _repository.AddUser(user);
            _repository.AddIdentity(new UserIdentity(IdentityProviders.Google, subject.Value, user.Id, now));
        }
        else
        {
            user.MarkSignedIn(now);
            await RemoveStaleSessionsAsync(user.Id, now, cancellationToken);
        }

        var token = _tokenFactory.Create();
        var session = new UserSession(
            Guid.CreateVersion7(now), user.Id, SessionPolicy.HashToken(token), now, now + SessionPolicy.Lifetime);
        _repository.AddSession(session);

        // The user, the identity and the session are written in one transaction.
        await _repository.SaveChangesAsync(cancellationToken);

        return new SignInResponse(token, session.ExpiresAt, new SignedInUser(user.CreatedAt));
    }

    /// <summary>
    /// Expired sessions go here because there is no cron on Render Free (ADR 007, section 3); of the live ones the
    /// least recently used beyond <see cref="SessionPolicy.MaxPerUser"/> − 1 go too, leaving room for the new one.
    /// </summary>
    private async Task RemoveStaleSessionsAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var sessions = await _repository.GetSessionsAsync(userId, cancellationToken);
        var expired = sessions.Where(session => session.ExpiresAt <= now);
        var overflow = sessions
            .Where(session => session.ExpiresAt > now)
            .OrderByDescending(session => session.LastUsedAt)
            .ThenByDescending(session => session.CreatedAt)
            .Skip(SessionPolicy.MaxPerUser - 1);

        _repository.RemoveSessions(expired.Concat(overflow).ToList());
    }
}
