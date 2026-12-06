namespace Prepround.Infrastructure.Mail;

/// <summary>Resend settings (ADR 009, section 7).</summary>
/// <param name="ResendApiKey">Secret: only user-secrets or the Render variable <c>Mail__ResendApiKey</c>.</param>
/// <param name="From">The verified sender, e.g. <c>Prepround &lt;noreply@prepround.space&gt;</c>.</param>
/// <param name="ReplyTo">The contact from <c>/privacy</c>; null sends no <c>reply_to</c>.</param>
public sealed record MailSettings(string ResendApiKey, string From, string? ReplyTo)
{
    public const string ResendApiKeyKey = "Mail:ResendApiKey";

    public const string FromKey = "Mail:From";

    public const string ReplyToKey = "Mail:ReplyTo";
}
