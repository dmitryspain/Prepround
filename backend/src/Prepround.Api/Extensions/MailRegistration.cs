using Microsoft.Extensions.DependencyInjection.Extensions;
using Prepround.Application.Abstractions;
using Prepround.Infrastructure.Mail;

namespace Prepround.Api.Extensions;

public static class MailRegistration
{
    /// <summary>
    /// Swaps <see cref="DisabledEmailSender"/> from AddInfrastructure for Resend when <c>Mail:ResendApiKey</c> is set
    /// (ADR 009, section 7). Kept out of AddInfrastructure: ContentTool shares it and sends no mail. Without the key
    /// transitions still work and letters stay owed for <c>/notify</c>.
    /// </summary>
    public static IServiceCollection AddResendMail(this IServiceCollection services, IConfiguration configuration)
    {
        var apiKey = configuration[MailSettings.ResendApiKeyKey]?.Trim();
        if (string.IsNullOrEmpty(apiKey))
        {
            return services;
        }

        services.AddSingleton(new MailSettings(
            apiKey,
            configuration[MailSettings.FromKey]?.Trim() ?? "",
            configuration[MailSettings.ReplyToKey]?.Trim() is { Length: > 0 } replyTo ? replyTo : null));
        services.RemoveAll<IEmailSender>();
        services.AddHttpClient<IEmailSender, ResendEmailSender>(client => client.Timeout = ResendEmailSender.Timeout);
        return services;
    }
}
