using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Prepround.Application.Accounts;
using Prepround.Domain.Shared;
using Prepround.Tests.Infrastructure;

namespace Prepround.Tests.Api;

/// <summary>
/// PRP-051, ADR 007 sections 2, 7, 8: sign-in, sessions, sign-out, <c>/api/me</c> and export through the real API on a
/// Testcontainers Postgres. Google is a fake verifier (the credential text is the <c>sub</c>), the clock is a manual one.
/// </summary>
[Collection(PostgresCollection.Name)]
public class AccountEndpointsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task First_sign_in_creates_one_user_and_one_identity_and_returns_token_expiry_and_created_at()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);

        var (status, body) = await api.SignInRawAsync("sub-1");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["token", "expiresAt", "user"], body.Select(pair => pair.Key).ToArray());
        Assert.Equal(["createdAt"], body["user"]!.AsObject().Select(pair => pair.Key).ToArray());
        Assert.Equal(Start.AddDays(60), body["expiresAt"]!.GetValue<DateTimeOffset>());
        Assert.Equal(Start, body["user"]!["createdAt"]!.GetValue<DateTimeOffset>());
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserIdentities" WHERE "Provider" = 'google' AND "Subject" = 'sub-1'"""));
    }

    [Fact]
    public async Task Signing_in_again_with_the_same_sub_gives_the_same_user_and_another_sub_a_new_one()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);

        await api.SignInAsync("sub-1");
        api.Time.Advance(TimeSpan.FromHours(3));
        var (_, again) = await api.SignInRawAsync("sub-1");

        Assert.Equal(Start, again["user"]!["createdAt"]!.GetValue<DateTimeOffset>());
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserIdentities" """));
        Assert.Equal(2L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSessions" """));
        Assert.Equal(Start.AddHours(3).UtcDateTime, await ScalarAsync<DateTime>(db, """SELECT "LastSeenAt" FROM "Users" """));

        await api.SignInAsync("sub-2");
        Assert.Equal(2L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
    }

    [Fact]
    public async Task Only_the_sha256_of_the_token_is_stored()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);

        var token = await api.SignInAsync("sub-1");

        var hash = await ScalarAsync<byte[]>(db, """SELECT "TokenHash" FROM "UserSessions" """);
        var row = await ScalarAsync<string>(db, """SELECT row_to_json(s)::text FROM "UserSessions" s""");
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(token)), hash);
        Assert.DoesNotContain(token, row);
        Assert.Equal(32, Convert.FromBase64String(ToBase64(token)).Length);
    }

    [Fact]
    public async Task Me_with_token_gives_created_at_and_provider()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var token = await api.SignInAsync("sub-1");

        var (status, text) = await api.SendAsync(HttpMethod.Get, "/api/me", token);

        Assert.Equal(HttpStatusCode.OK, status);
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.Equal(["createdAt", "provider", "isAdmin"], body.Select(pair => pair.Key).ToArray());
        Assert.Equal("google", body["provider"]!.GetValue<string>());
        Assert.Equal(Start, body["createdAt"]!.GetValue<DateTimeOffset>());
    }

    public static TheoryData<string?> BadTokens => [(string?)null, "random-token-that-was-never-issued", ""];

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task Me_without_a_valid_token_is_401_with_no_body(string? token)
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        await api.SignInAsync("sub-1");

        foreach (var path in new[] { "/api/me", "/api/me/export" })
        {
            var (status, text) = await api.SendAsync(HttpMethod.Get, path, token);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("", text);
        }

        var (deleteStatus, _) = await api.SendAsync(HttpMethod.Delete, "/api/me", token);
        var (signOutStatus, _) = await api.SendAsync(HttpMethod.Delete, "/api/auth/session", token);
        Assert.Equal(HttpStatusCode.Unauthorized, deleteStatus);
        Assert.Equal(HttpStatusCode.Unauthorized, signOutStatus);
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
    }

    [Fact]
    public async Task Sign_out_ends_only_this_session()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var phone = await api.SignInAsync("sub-1");
        var laptop = await api.SignInAsync("sub-1");

        var (signOut, text) = await api.SendAsync(HttpMethod.Delete, "/api/auth/session", phone);

        Assert.Equal(HttpStatusCode.NoContent, signOut);
        Assert.Equal("", text);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, "/api/me", phone)).Status);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", laptop)).Status);
    }

    [Fact]
    public async Task Session_unused_for_61_days_is_401()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var token = await api.SignInAsync("sub-1");

        api.Time.Advance(TimeSpan.FromDays(61));

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
    }

    [Fact]
    public async Task Session_lives_60_days_from_last_use_which_is_written_at_most_once_a_day()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var token = await api.SignInAsync("sub-1");

        api.Time.Advance(TimeSpan.FromHours(23));
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
        Assert.Equal(Start.UtcDateTime, await ScalarAsync<DateTime>(db, """SELECT "LastUsedAt" FROM "UserSessions" """));

        // Day 59: used again, so the 60 days start over from here.
        api.Time.Advance(TimeSpan.FromDays(59) - TimeSpan.FromHours(23));
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
        Assert.Equal(Start.AddDays(59).UtcDateTime, await ScalarAsync<DateTime>(db, """SELECT "LastUsedAt" FROM "UserSessions" """));

        // Day 118: past 60 days from sign-in, within 60 days of the last use.
        api.Time.Advance(TimeSpan.FromDays(59));
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);

        api.Time.Advance(TimeSpan.FromDays(60));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
    }

    [Fact]
    public async Task Eleventh_sign_in_keeps_ten_sessions_dropping_the_least_recently_used()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var tokens = new List<string>();
        for (var i = 0; i < 11; i++)
        {
            // A new IP for each sign-in: the auth limit is 10 a minute per IP.
            tokens.Add(await api.SignInAsync("sub-1", ip: $"203.0.113.{i + 1}"));
            api.Time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(10L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSessions" """));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, "/api/me", tokens[0])).Status);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", tokens[1])).Status);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", tokens[10])).Status);
    }

    [Fact]
    public async Task Sign_in_removes_the_users_expired_sessions()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        await api.SignInAsync("sub-1");
        await api.SignInAsync("sub-2");

        api.Time.Advance(TimeSpan.FromDays(61));
        await api.SignInAsync("sub-1");

        // The other user's expired session is left for that user's own next sign-in.
        Assert.Equal(2L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSessions" """));
        Assert.Equal(1L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "UserSessions" WHERE "ExpiresAt" > '{Start.AddDays(61):O}'"""));
    }

    [Fact]
    public async Task Delete_me_removes_every_row_of_the_user_anonymizes_suggestions_and_kills_the_token()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var token = await api.SignInAsync("sub-1");
        await api.SignInAsync("sub-1");
        var other = await api.SignInAsync("sub-2");
        var userId = await UserIdAsync(db, "sub-1");
        var otherId = await UserIdAsync(db, "sub-2");
        await PostgresFixture.ExecuteAsync(
            db, ResultAndSeenSql(userId) + ResultAndSeenSql(otherId) + SuggestionSql(userId) + SuggestionSql(otherId));

        var (status, text) = await api.SendAsync(HttpMethod.Delete, "/api/me", token);

        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.Equal("", text);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
        Assert.Equal(0L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "Users" WHERE "Id" = '{userId}'"""));
        foreach (var table in new[] { "UserIdentities", "UserSessions", "TestResults", "UserSeenQuestions", "QuestionSuggestions" })
        {
            Assert.Equal(0L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "{table}" WHERE "UserId" = '{userId}'"""));
            Assert.True(await ScalarAsync<long>(db, $"""SELECT count(*) FROM "{table}" WHERE "UserId" = '{otherId}'""") > 0, table);
        }

        // PRP-080 (ADR 009, section 4): the suggestion stays, without the link and the email; the other one is untouched.
        Assert.Equal(1L, await ScalarAsync<long>(db, """
            SELECT count(*) FROM "QuestionSuggestions"
            WHERE "UserId" IS NULL AND "Email" IS NULL AND "MailPending" IS NULL AND "Status" = 'pending'
            """));
        Assert.Equal(1L, await ScalarAsync<long>(db, $"""
            SELECT count(*) FROM "QuestionSuggestions" WHERE "UserId" = '{otherId}' AND "Email" = 'person@example.com'
            """));

        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", other)).Status);
    }

    [Fact]
    public async Task Export_of_a_new_account_has_empty_results_and_seen_ids()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var token = await api.SignInAsync("sub-1");

        var (status, text) = await api.SendAsync(HttpMethod.Get, "/api/me/export", token);

        Assert.Equal(HttpStatusCode.OK, status);
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.Equal(["createdAt", "provider", "results", "seenQuestionIds", "suggestions"], body.Select(pair => pair.Key).ToArray());
        Assert.Equal("google", body["provider"]!.GetValue<string>());
        Assert.Empty(body["results"]!.AsArray());
        Assert.Empty(body["seenQuestionIds"]!.AsArray());
    }

    [Fact]
    public async Task Export_carries_stored_results_as_nested_json_and_seen_ids_of_this_user_only()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);
        var token = await api.SignInAsync("sub-1");
        await api.SignInAsync("sub-2");
        await PostgresFixture.ExecuteAsync(db, ResultAndSeenSql(await UserIdAsync(db, "sub-1")) + ResultAndSeenSql(await UserIdAsync(db, "sub-2")));

        var (_, text) = await api.SendAsync(HttpMethod.Get, "/api/me/export", token);

        var body = JsonNode.Parse(text)!.AsObject();
        var result = Assert.Single(body["results"]!.AsArray())!.AsObject();
        Assert.Equal(1732960000000L, result["id"]!.GetValue<long>());
        Assert.Equal("it", result["setup"]!["fieldId"]!.GetValue<string>());
        Assert.Equal(JsonValueKindArray, result["topics"]!.GetValueKind());
        Assert.Equal(["sql-001", "sql-002"], body["seenQuestionIds"]!.AsArray().Select(id => id!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task Bad_credential_is_400_invalid_credential_and_creates_nothing()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);

        var (status, body) = await api.SignInRawAsync("bad");
        var (emptyStatus, empty) = await api.SignInRawAsync(null);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(AuthErrors.InvalidCredentialCode, body["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.BadRequest, emptyStatus);
        Assert.Equal(AuthErrors.CredentialRequiredCode, empty["code"]!.GetValue<string>());
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
    }

    [Fact]
    public async Task Eleventh_sign_in_within_a_minute_from_one_ip_gets_429_and_another_ip_does_not()
    {
        // The empty body fails before the database, so no database is needed.
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = null });
        using var client = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
        {
            statuses.Add(await PostSignInAsync(client, "{}", "203.0.113.7"));
        }

        Assert.All(statuses.Take(10), status => Assert.Equal(HttpStatusCode.BadRequest, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[10]);
        Assert.Equal(HttpStatusCode.BadRequest, await PostSignInAsync(client, "{}", "203.0.113.8"));
    }

    [Fact]
    public async Task Without_client_id_sign_in_is_503_and_the_api_still_answers()
    {
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?>
        {
            [ApiFactory.ConnectionStringKey] = null,
            ["Auth:Google:ClientId"] = "",
        });
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var signIn = await client.PostAsync("/api/auth/google", Json("""{"credential":"x"}"""), ct);
        using var health = await client.GetAsync("/api/health", ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, signIn.StatusCode);
        Assert.Equal(AuthErrors.SignInDisabledCode, JsonNode.Parse(await signIn.Content.ReadAsStringAsync(ct))!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task With_client_id_a_credential_that_is_not_a_jwt_is_400()
    {
        // The curl criterion of the card, in process: the real verifier, no network (not a JWT, so no key fetch).
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?>
        {
            [ApiFactory.ConnectionStringKey] = null,
            ["Auth:Google:ClientId"] = "test-client.apps.googleusercontent.com",
        });
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var response = await client.PostAsync("/api/auth/google", Json("""{"credential":"x"}"""), ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(AuthErrors.InvalidCredentialCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Public_endpoints_ignore_a_stale_bearer_token()
    {
        // [Authorize] is only on account endpoints: a stale token must not turn catalog or tests into 401.
        var db = await postgres.CreateDatabaseAsync();
        await using var api = Api(db);

        foreach (var (method, path, content) in new (HttpMethod, string, string?)[]
                 {
                     (HttpMethod.Get, "/api/catalog", null),
                     (HttpMethod.Post, "/api/tests", "{}"),
                     (HttpMethod.Get, "/api/health", null),
                 })
        {
            var (anonymous, _) = await api.SendAsync(method, path, null, content);
            var (stale, _) = await api.SendAsync(method, path, "random-token-that-was-never-issued", content);
            Assert.NotEqual(HttpStatusCode.Unauthorized, anonymous);
            Assert.Equal(anonymous, stale);
        }
    }

    [Fact]
    public async Task Logs_at_information_carry_neither_the_credential_nor_tokens()
    {
        var db = await postgres.CreateDatabaseAsync();
        var logs = new ListLoggerProvider();
        await using var api = Api(db, logs);
        const string credential = "credential-secret-sub";

        var token = await api.SignInAsync(credential);
        await api.SendAsync(HttpMethod.Get, "/api/me", token);
        await api.SendAsync(HttpMethod.Get, "/api/me", "stale-token-secret");
        await api.SendAsync(HttpMethod.Delete, "/api/auth/session", token);
        await api.SendAsync(HttpMethod.Get, "/api/me", token);

        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, message => message.Contains(credential) || message.Contains(token) || message.Contains("stale-token-secret"));
    }

    private const System.Text.Json.JsonValueKind JsonValueKindArray = System.Text.Json.JsonValueKind.Array;

    private static string ResultAndSeenSql(Guid userId) => $"""
        INSERT INTO "TestResults"
            ("UserId", "ClientId", "FinishedAt", "FieldId", "Setup", "Correct", "Total", "Percent", "ElapsedMs", "Topics", "Answers", "CreatedAt")
            VALUES ('{userId}', 1732960000000, now(), 'it', '{"{\"fieldId\":\"it\"}"}', 3, 4, 75, 61000, '[]', '[]', now());
        INSERT INTO "UserSeenQuestions" ("UserId", "QuestionId") VALUES ('{userId}', 'sql-002'), ('{userId}', 'sql-001');
        """;

    /// <summary>PRP-073 (ADR 009, section 4): a pending suggestion with the email that must go with the account.</summary>
    private static string SuggestionSql(Guid userId) => $"""
        INSERT INTO "QuestionSuggestions" ("Id", "UserId", "TopicId", "LevelId", "Language", "Payload", "Status", "Email", "CreatedAt")
            VALUES (gen_random_uuid(), '{userId}', 'sql', 'level-b', 'uk', '{"{\"text\":\"Що?\",\"options\":[]}"}', 'pending', 'person@example.com', now());
        """;

    private static async Task<Guid> UserIdAsync(string db, string subject) =>
        await ScalarAsync<Guid>(db, $"""SELECT "UserId" FROM "UserIdentities" WHERE "Subject" = '{subject}'""");

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }

    private static string ToBase64(string base64Url)
    {
        var text = base64Url.Replace('-', '+').Replace('_', '/');
        return text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<HttpStatusCode> PostSignInAsync(HttpClient client, string json, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/google") { Content = Json(json) };
        request.Headers.Add("X-Forwarded-For", ip);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static AccountApi Api(string db, ListLoggerProvider? logs = null)
    {
        var time = new ManualTimeProvider(Start);
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting(ApiFactory.ConnectionStringKey, db);
            if (logs is not null)
            {
                builder.UseSetting("Logging:LogLevel:Default", "Information");
                builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Information");
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IGoogleIdTokenVerifier>();
                services.AddSingleton<IGoogleIdTokenVerifier, FakeGoogleVerifier>();
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(time);
            });
        });
        return new AccountApi(factory, time);
    }

    private sealed class AccountApi(WebApplicationFactory<Program> factory, ManualTimeProvider time) : IAsyncDisposable
    {
        private readonly HttpClient _client = factory.CreateClient();

        public ManualTimeProvider Time { get; } = time;

        public async Task<string> SignInAsync(string subject, string ip = "203.0.113.200")
        {
            var (status, body) = await SignInRawAsync(subject, ip);
            Assert.Equal(HttpStatusCode.OK, status);
            return body["token"]!.GetValue<string>();
        }

        public async Task<(HttpStatusCode Status, JsonObject Body)> SignInRawAsync(string? subject, string ip = "203.0.113.200")
        {
            var json = subject is null ? "{}" : new JsonObject { ["credential"] = subject }.ToJsonString();
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/google") { Content = Json(json) };
            request.Headers.Add("X-Forwarded-For", ip);
            using var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            return (response.StatusCode, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!.AsObject());
        }

        public async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpMethod method, string path, string? token, string? json = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            if (json is not null)
            {
                request.Content = Json(json);
            }

            using var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

/// <summary>Google without Google: the credential text is the <c>sub</c>; "bad" is a credential that fails the checks.</summary>
internal sealed class FakeGoogleVerifier : IGoogleIdTokenVerifier
{
    public Task<Result<GoogleIdentity>> VerifyAsync(string credential, CancellationToken cancellationToken) =>
        Task.FromResult(credential == "bad"
            ? Result.Failure<GoogleIdentity>(AuthErrors.InvalidCredential)
            : Result.Success(new GoogleIdentity(credential, null, false)));
}

/// <summary>A clock that moves only when the test says so.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public void Advance(TimeSpan by) => _now += by;

    public override DateTimeOffset GetUtcNow() => _now;
}

/// <summary>Collects every formatted log message, whatever the category.</summary>
internal sealed class ListLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public ILogger CreateLogger(string categoryName) => new ListLogger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class ListLogger(ListLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                provider.Messages.Enqueue($"{category}: {formatter(state, exception)} {exception}");
            }
        }
    }
}
