using Prepround.Application.Abstractions;
using Prepround.Domain.Shared;

namespace Prepround.Infrastructure.Mail;

/// <summary>No mail service configured: every letter stays owed (<c>mailPending</c>) and transitions still work.</summary>
public sealed class DisabledEmailSender : IEmailSender
{
    public Task<Result> SendAsync(EmailMessage message, string idempotencyKey, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure(MailErrors.Disabled));
}
