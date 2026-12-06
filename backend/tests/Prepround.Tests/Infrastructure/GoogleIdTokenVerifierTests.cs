using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Prepround.Application.Accounts;
using Prepround.Infrastructure.Auth;

namespace Prepround.Tests.Infrastructure;

/// <summary>
/// PRP-051, ADR 007 section 2: Google ID tokens signed with a test RSA key that a fake configuration manager hands out
/// as Google's JWKS. Nothing goes to the network.
/// </summary>
public class GoogleIdTokenVerifierTests
{
    private const string ClientId = "test-client.apps.googleusercontent.com";
    private const string Subject = "109876543210987654321";
    private const string GoogleIssuer = "https://accounts.google.com";

    private static readonly RsaSecurityKey GoogleKey = NewKey("google-kid");

    [Fact]
    public async Task Valid_token_gives_its_sub()
    {
        var (verifier, keys) = Verifier();

        var result = await verifier.VerifyAsync(Token(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        Assert.Equal(Subject, result.Value.Subject);
        Assert.Equal(0, keys.Refreshes);
    }

    [Fact]
    public async Task Issuer_without_scheme_is_accepted_too()
    {
        var (verifier, _) = Verifier();

        var result = await verifier.VerifyAsync(Token(issuer: "accounts.google.com"), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
    }

    [Fact]
    public async Task Token_expired_a_minute_ago_is_still_accepted_within_the_two_minute_skew()
    {
        var (verifier, _) = Verifier();

        var result = await verifier.VerifyAsync(
            Token(expires: DateTime.UtcNow.AddMinutes(-1)), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
    }

    public static TheoryData<string> Rejected => ["foreign audience", "foreign issuer", "expired beyond skew", "no sub", "empty sub", "other key same kid", "other key other kid", "alg none", "hs256", "not a jwt", "three garbage parts"];

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task Bad_token_gives_invalid_credential(string reason)
    {
        var (verifier, _) = Verifier();
        var credential = reason switch
        {
            "foreign audience" => Token(audience: "someone-else.apps.googleusercontent.com"),
            "foreign issuer" => Token(issuer: "https://evil.example"),
            "expired beyond skew" => Token(expires: DateTime.UtcNow.AddMinutes(-3)),
            "no sub" => Token(subject: null),
            "empty sub" => Token(subject: ""),
            "other key same kid" => Token(key: NewKey("google-kid")),
            "other key other kid" => Token(key: NewKey("forged-kid")),
            "alg none" => Unsigned(),
            "hs256" => Token(credentials: new SigningCredentials(
                new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) { KeyId = "google-kid" }, SecurityAlgorithms.HmacSha256)),
            "not a jwt" => "x",
            "three garbage parts" => "a.b.c",
            _ => throw new ArgumentOutOfRangeException(nameof(reason)),
        };

        var result = await verifier.VerifyAsync(credential, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure, reason);
        Assert.Equal(AuthErrors.InvalidCredentialCode, result.Error.Code);
    }

    [Fact]
    public async Task Unknown_kid_triggers_one_key_refresh_and_a_rotated_key_is_then_accepted()
    {
        // Google rotates keys: the cached set lacks the new one until a refresh.
        var rotated = NewKey("rotated-kid");
        var (verifier, keys) = Verifier();
        keys.AfterRefresh = rotated;

        var result = await verifier.VerifyAsync(Token(key: rotated), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        Assert.Equal(1, keys.Refreshes);
    }

    [Fact]
    public async Task Without_client_id_sign_in_is_disabled_and_no_keys_are_fetched()
    {
        var keys = new FakeGoogleKeys(GoogleKey);
        var verifier = new GoogleIdTokenVerifier(new GoogleAuthSettings(""), keys);

        var result = await verifier.VerifyAsync(Token(), TestContext.Current.CancellationToken);

        Assert.Equal(AuthErrors.SignInDisabledCode, result.Error.Code);
        Assert.Equal(0, keys.Fetches);
    }

    [Fact]
    public async Task Text_that_is_not_a_jwt_costs_no_key_fetch()
    {
        var (verifier, keys) = Verifier();

        await verifier.VerifyAsync("x", TestContext.Current.CancellationToken);

        Assert.Equal(0, keys.Fetches);
    }

    private static (GoogleIdTokenVerifier Verifier, FakeGoogleKeys Keys) Verifier()
    {
        var keys = new FakeGoogleKeys(GoogleKey);
        return (new GoogleIdTokenVerifier(new GoogleAuthSettings(ClientId), keys), keys);
    }

    private static RsaSecurityKey NewKey(string kid) => new(RSA.Create(2048)) { KeyId = kid };

    private static string Token(
        string issuer = GoogleIssuer,
        string audience = ClientId,
        string? subject = Subject,
        DateTime? expires = null,
        SecurityKey? key = null,
        SigningCredentials? credentials = null)
    {
        var exp = expires ?? DateTime.UtcNow.AddHours(1);
        var claims = new Dictionary<string, object> { ["email"] = "person@example.com" };
        if (subject is not null)
        {
            claims["sub"] = subject;
        }

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = exp.AddHours(-1),
            NotBefore = exp.AddHours(-1),
            Expires = exp,
            Claims = claims,
            SigningCredentials = credentials ?? new SigningCredentials(key ?? GoogleKey, SecurityAlgorithms.RsaSha256),
        });
    }

    /// <summary>A well-formed token with <c>alg: none</c> and an empty signature.</summary>
    private static string Unsigned()
    {
        var now = DateTimeOffset.UtcNow;
        var header = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT","kid":"google-kid"}"""));
        var payload = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $$"""{"iss":"{{GoogleIssuer}}","aud":"{{ClientId}}","sub":"{{Subject}}","iat":{{now.AddMinutes(-1).ToUnixTimeSeconds()}},"exp":{{now.AddHours(1).ToUnixTimeSeconds()}}}"""));
        return $"{header}.{payload}.";
    }
}

/// <summary>Google's JWKS as the configuration manager serves it; counts fetches and refreshes.</summary>
internal sealed class FakeGoogleKeys : Microsoft.IdentityModel.Protocols.IConfigurationManager<OpenIdConnectConfiguration>
{
    private readonly OpenIdConnectConfiguration _configuration = new();
    private bool _refreshRequested;

    public FakeGoogleKeys(SecurityKey key)
    {
        _configuration.SigningKeys.Add(key);
    }

    /// <summary>A key that appears in the JWKS only after a refresh, like a rotated Google key.</summary>
    public SecurityKey? AfterRefresh { get; set; }

    public int Fetches { get; private set; }

    public int Refreshes { get; private set; }

    public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
    {
        Fetches++;
        if (_refreshRequested && AfterRefresh is not null && !_configuration.SigningKeys.Contains(AfterRefresh))
        {
            _configuration.SigningKeys.Add(AfterRefresh);
        }

        return Task.FromResult(_configuration);
    }

    public void RequestRefresh()
    {
        Refreshes++;
        _refreshRequested = true;
    }
}
