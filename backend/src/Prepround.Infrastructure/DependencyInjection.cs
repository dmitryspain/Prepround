using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Prepround.Application.Accounts;
using Prepround.Application.Catalog;
using Prepround.Application.Content;
using Prepround.Application.Content.Import;
using Prepround.Application.History;
using Prepround.Application.Questions;
using Prepround.Application.TestGeneration;
using Prepround.Infrastructure.Auth;
using Prepround.Infrastructure.Content;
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

        return services;
    }
}
