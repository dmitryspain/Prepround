using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Prepround.Application.Abstractions;
using Prepround.Application.Accounts;
using Prepround.Application.Catalog;
using Prepround.Application.Content;
using Prepround.Application.Content.Import;
using Prepround.Application.History;
using Prepround.Application.Questions;
using Prepround.Application.Suggestions;
using Prepround.Application.TestGeneration;
using Prepround.Application.Theory;
using Prepround.Infrastructure.Auth;
using Prepround.Infrastructure.Content;
using Prepround.Infrastructure.Mail;
using Prepround.Infrastructure.Repositories;

namespace Prepround.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Key under ConnectionStrings; the value lives only in user-secrets or environment variables.</summary>
    public const string ConnectionStringName = "Prepround";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // The options callback runs on first resolve of the context, not at startup,
        // so the API (and /api/health) starts without a connection string or a running database.
        services.AddDbContext<PreproundContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString(ConnectionStringName)));

        // Stateless, so one reader serves every scope; validate resolves it without touching the database.
        services.AddSingleton<IContentReader, YamlContentReader>();

        // Scoped like the context it wraps.
        services.AddScoped<ICatalogImportRepository, CatalogImportRepository>();
        services.AddScoped<ICatalogReadRepository, CatalogReadRepository>();
        services.AddScoped<ITestGenerationRepository, TestGenerationRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<IHistoryRepository, HistoryRepository>();
        services.AddScoped<IQuestionReadRepository, QuestionReadRepository>();
        services.AddScoped<ISuggestionRepository, SuggestionRepository>();
        services.AddScoped<ITheoryReadRepository, TheoryReadRepository>();
        services.AddScoped<IAdminAccess, AdminAccess>();

        // Read on first resolve, like the connection string: a missing Client ID turns only sign-in off.
        services.AddSingleton(_ => new GoogleAuthSettings(configuration[GoogleAuthSettings.ClientIdKey]));

        // One instance caches Google's keys for the whole process; nothing is fetched until the first sign-in.
        // A service of its own, so tests swap in their own keys.
        services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(_ =>
            new ConfigurationManager<OpenIdConnectConfiguration>(
                GoogleIdTokenVerifier.DiscoveryAddress,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = true }));
        services.AddSingleton<IGoogleIdTokenVerifier, GoogleIdTokenVerifier>();
        services.AddSingleton<ISignInAvailability, SignInAvailability>();

        // Read on first resolve like the rest, so a Render variable or a test setting changes them without a build.
        services.AddSingleton(_ => new AdminSettings(
            configuration.GetSection(AdminSettings.GoogleSubjectsKey).GetChildren()
                .Select(subject => subject.Value?.Trim())
                .OfType<string>()
                .Where(subject => subject.Length > 0)
                .ToList(),
            ParseSha256(configuration[AdminSettings.ApiKeySha256Key])));
        services.AddSingleton(_ => new SuggestionSettings(
            PositiveOr(configuration[SuggestionSettings.MaxPendingPerUserKey], SuggestionLimits.DefaultMaxPendingPerUser),
            PositiveOr(configuration[SuggestionSettings.MaxPendingTotalKey], SuggestionLimits.DefaultMaxPendingTotal)));

        // Without Mail:ResendApiKey letters stay owed and /notify sends them later; the API swaps in Resend (AddResendMail).
        services.AddSingleton<IEmailSender, DisabledEmailSender>();

        return services;
    }

    /// <summary>64 hex digits, any case; anything else turns the machine key off instead of matching by accident.</summary>
    private static byte[]? ParseSha256(string? value)
    {
        var hex = value?.Trim();
        return hex is { Length: 64 } && hex.All(char.IsAsciiHexDigit) ? Convert.FromHexString(hex) : null;
    }

    /// <summary>A missing or malformed limit falls back to the default instead of blocking every suggestion.</summary>
    private static int PositiveOr(string? value, int fallback) =>
        int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
}
