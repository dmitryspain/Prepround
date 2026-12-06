using Prepround.Domain.Shared;

namespace Prepround.Application.Abstractions;

/// <summary>Plain-text letter (ADR 009, section 6): no HTML, so nothing typed by a person can turn into markup.</summary>
public sealed record EmailMessage(string To, string Subject, string Text);

/// <summary>Sends letters (ADR 009, section 7). The implementation lives in Infrastructure.</summary>
public interface IEmailSender
{
    /// <param name="idempotencyKey">
    /// The same key for a repeated letter, so a retry after a lost answer does not deliver it twice.
    /// </param>
    Task<Result> SendAsync(EmailMessage message, string idempotencyKey, CancellationToken cancellationToken);
}

public static class MailErrors
{
    public const string DisabledCode = "Mail.Disabled";

    public const string SendFailedCode = "Mail.SendFailed";

    public static readonly Error Disabled = new(DisabledCode, "Пошту вимкнено: лист не надіслано.");

    public static readonly Error SendFailed = new(SendFailedCode, "Поштовий сервіс не прийняв лист: його можна повторити через notify.");
}
