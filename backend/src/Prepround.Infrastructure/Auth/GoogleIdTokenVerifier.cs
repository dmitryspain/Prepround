using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Prepround.Application.Accounts;
using Prepround.Domain.Shared;

namespace Prepround.Infrastructure.Auth;

/// <summary>
/// Checks a Google ID token the way Google documents it (ADR 007, section 2): an RS256 signature by a key from Google's
/// JWKS, either form of Google's issuer, our Client ID as the audience, an unexpired token and a non-empty <c>sub</c>.
/// The email claims come along for suggestions (ADR 009, section 4).
/// </summary>
/// <remarks>
/// Logs nothing on purpose, so neither the credential nor anything read from it can reach the logs.
/// The keys come through <see cref="IConfigurationManager{T}"/>, so tests sign tokens with their own key.
/// </remarks>
public sealed class GoogleIdTokenVerifier : IGoogleIdTokenVerifier
{
    public const string DiscoveryAddress = "https://accounts.google.com/.well-known/openid-configuration";

    /// <summary>Google issues ID tokens with either form.</summary>
    public static readonly IReadOnlyList<string> ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];

    /// <summary>Tolerance for the clocks of Google, the browser and Render drifting apart.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    private readonly GoogleAuthSettings _settings;
    private readonly IConfigurationManager<OpenIdConnectConfiguration> _configurationManager;
    private readonly JsonWebTokenHandler _tokenHandler = new();

    public GoogleIdTokenVerifier(
        GoogleAuthSettings settings,
        IConfigurationManager<OpenIdConnectConfiguration> configurationManager)
    {
        _settings = settings;
        _configurationManager = configurationManager;
    }

    public async Task<Result<GoogleIdentity>> VerifyAsync(string credential, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_settings.ClientId))
        {
            return Result.Failure<GoogleIdentity>(AuthErrors.SignInDisabled);
        }

        // Before fetching Google's keys: text that is not even a JWT costs no network call.
        if (!_tokenHandler.CanReadToken(credential))
        {
            return Result.Failure<GoogleIdentity>(AuthErrors.InvalidCredential);
        }

        var configuration = await _configurationManager.GetConfigurationAsync(cancellationToken);
        var result = await ValidateAsync(credential, configuration, _settings.ClientId);
        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Google rotates its keys: a token signed with a key newer than the cached set gets one refresh.
            // The configuration manager throttles refreshes, so forged kids cannot hammer Google.
            _configurationManager.RequestRefresh();
            configuration = await _configurationManager.GetConfigurationAsync(cancellationToken);
            result = await ValidateAsync(credential, configuration, _settings.ClientId);
        }

        return result.IsValid && result.SecurityToken is JsonWebToken { Subject: { Length: > 0 } subject } token
            ? new GoogleIdentity(subject, Email(token), EmailVerified(token))
            : Result.Failure<GoogleIdentity>(AuthErrors.InvalidCredential);
    }

    private static string? Email(JsonWebToken token) =>
        token.TryGetPayloadValue<string>("email", out var email) && !string.IsNullOrWhiteSpace(email) ? email : null;

    /// <summary>Google sends a JSON boolean; older tokens carried the string "true", so both count.</summary>
    private static bool EmailVerified(JsonWebToken token)
    {
        if (token.TryGetPayloadValue<bool>("email_verified", out var verified))
        {
            return verified;
        }

        return token.TryGetPayloadValue<string>("email_verified", out var text)
               && bool.TryParse(text, out verified)
               && verified;
    }

    private Task<TokenValidationResult> ValidateAsync(
        string credential, OpenIdConnectConfiguration configuration, string clientId) =>
        _tokenHandler.ValidateTokenAsync(credential, new TokenValidationParameters
        {
            ValidIssuers = ValidIssuers,
            ValidAudience = clientId,
            IssuerSigningKeys = configuration.SigningKeys,
            // Google signs with RS256 only; pinning it rules out alg: none and algorithm confusion.
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ClockSkew = ClockSkew,
        });
}
