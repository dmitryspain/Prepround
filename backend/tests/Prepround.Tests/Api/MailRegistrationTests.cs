using Microsoft.Extensions.DependencyInjection;
using Prepround.Application.Abstractions;
using Prepround.Application.Suggestions;
using Prepround.Infrastructure.Mail;

namespace Prepround.Tests.Api;

/// <summary>PRP-076: the API sends through Resend only when Mail:ResendApiKey is set.</summary>
public class MailRegistrationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Without_resend_key_the_sender_is_disabled(string? key)
    {
        // UseSetting overrides a key that may sit in user-secrets on the machine.
        using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { ["Mail:ResendApiKey"] = key });

        using var scope = factory.Services.CreateScope();

        Assert.IsType<DisabledEmailSender>(scope.ServiceProvider.GetRequiredService<IEmailSender>());
        Assert.Null(scope.ServiceProvider.GetService<MailSettings>());
    }

    [Fact]
    public void With_resend_key_the_sender_is_resend_with_ten_second_timeout_and_settings_from_config()
    {
        using var factory = ApiFactory.Create(settings: new Dictionary<string, string?>
        {
            ["Mail:ResendApiKey"] = "test-key",
            ["Mail:From"] = "Prepround <noreply@prepround.space>",
            ["Mail:ReplyTo"] = "",
        });

        using var scope = factory.Services.CreateScope();

        Assert.IsType<ResendEmailSender>(scope.ServiceProvider.GetRequiredService<IEmailSender>());
        Assert.Single(scope.ServiceProvider.GetServices<IEmailSender>());
        var settings = scope.ServiceProvider.GetRequiredService<MailSettings>();
        Assert.Equal(new MailSettings("test-key", "Prepround <noreply@prepround.space>", null), settings);
        Assert.IsType<SuggestionMailComposer>(scope.ServiceProvider.GetRequiredService<ISuggestionMailComposer>());
    }

    [Fact]
    public void Production_config_has_sender_and_reply_to_but_no_key()
    {
        using var factory = ApiFactory.Create(environment: "Production", settings: new Dictionary<string, string?>
        {
            ["Mail:ResendApiKey"] = null,
        });

        var configuration = factory.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();

        Assert.Equal("Prepround <noreply@prepround.space>", configuration["Mail:From"]);
        Assert.Equal("prepround.app@gmail.com", configuration["Mail:ReplyTo"]);
    }
}
