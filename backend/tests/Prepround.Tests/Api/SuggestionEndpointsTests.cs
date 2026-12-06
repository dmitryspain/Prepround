using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prepround.Application.Accounts;
using Prepround.Domain.Shared;
using Prepround.Tests.Infrastructure;

namespace Prepround.Tests.Api;

/// <summary>
/// PRP-074, spec 5.8 and 5.5: <c>POST /api/suggestions</c>, <c>isAdmin</c> and suggestions in the export, through the
/// real API on a Testcontainers Postgres. Google is <see cref="SuggestionGoogleVerifier"/> (<c>sub|email|1</c>).
/// The catalog has two fields so that a level of the other field can be tried.
/// </summary>
[Collection(PostgresCollection.Name)]
public class SuggestionEndpointsTests(PostgresFixture postgres)
{
    private const string Path = "/api/suggestions";

    private const string CatalogSql = """
        INSERT INTO "Fields" ("Id", "Title", "IsActive") VALUES ('f-it', 'IT', true), ('f-design', 'Design', true);
        INSERT INTO "Levels" ("FieldId", "Id", "Title", "Rank", "IsActive") VALUES
          ('f-it', 'lvl-1', 'L1', 1, true), ('f-it', 'lvl-2', 'L2', 2, true), ('f-it', 'lvl-old', 'Old', 3, false),
          ('f-design', 'lvl-x', 'X', 1, true);
        INSERT INTO "Topics" ("FieldId", "Id", "Title", "Description", "IsActive") VALUES
          ('f-it', 't-sql', 'SQL', 'd', true), ('f-it', 't-old', 'Old', 'd', false), ('f-design', 't-ux', 'UX', 'd', true);
        """;

    [Fact]
    public async Task Valid_body_gives_201_and_a_pending_row_with_the_email_from_the_credential_not_the_body()
    {
        var (db, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        var body = Body();
        body["email"] = "attacker@evil.test";
        body["text"] = "   Що повертає COUNT(*) для порожньої таблиці?   ";

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, body.ToJsonString());

        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
        var answer = JsonNode.Parse(text)!.AsObject();
        Assert.Equal(["id", "status", "createdAt"], answer.Select(pair => pair.Key).ToArray());
        Assert.Equal("pending", answer["status"]!.GetValue<string>());
        Assert.Equal(AccountTestApi.Start, answer["createdAt"]!.GetValue<DateTimeOffset>());
        Assert.EndsWith("+00:00", answer["createdAt"]!.GetValue<string>());
        var id = answer["id"]!.GetValue<Guid>();

        Assert.Equal("u1@example.com", await ScalarAsync<string>(db, $"""SELECT "Email" FROM "QuestionSuggestions" WHERE "Id" = '{id}'"""));
        Assert.Equal("pending|t-sql|lvl-2|uk", await ScalarAsync<string>(db,
            """SELECT "Status" || '|' || "TopicId" || '|' || "LevelId" || '|' || "Language" FROM "QuestionSuggestions" """));
        Assert.Equal("Що повертає COUNT(*) для порожньої таблиці?",
            await ScalarAsync<string>(db, """SELECT "Payload" ->> 'text' FROM "QuestionSuggestions" """));
        Assert.Equal(1L, await ScalarAsync<long>(db,
            """SELECT count(*) FROM "QuestionSuggestions" s JOIN "UserIdentities" i ON i."UserId" = s."UserId" WHERE i."Subject" = 'sub-1'"""));
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" WHERE "Payload"::text LIKE '%evil%'"""));
    }

    [Fact]
    public async Task Upper_bounds_of_every_field_are_accepted()
    {
        var (_, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        var body = Body();
        body["text"] = new string('т', 600);
        body["code"] = new string('c', 2000);
        body["options"] = Options((new string('a', 300), true), ("b", true), ("c", true), ("d", false));
        body["explanation"] = new string('e', 1500);
        body["sourceUrl"] = "https://example.com/" + new string('p', 500 - "https://example.com/".Length);

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, body.ToJsonString());

        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
    }

    public static TheoryData<string, string> BadBodies => new()
    {
        { "credential-empty", "Suggestions.CredentialRequired" },
        { "credential-missing", "Suggestions.CredentialRequired" },
        { "consent-false", "Suggestions.ConsentRequired" },
        { "consent-missing", "Suggestions.ConsentRequired" },
        { "language-de", "Suggestions.InvalidLanguage" },
        { "topic-unknown", "Suggestions.TopicNotFound" },
        { "topic-inactive", "Suggestions.TopicNotFound" },
        { "level-unknown", "Suggestions.LevelNotFound" },
        { "level-other-field", "Suggestions.LevelNotFound" },
        { "level-inactive", "Suggestions.LevelNotFound" },
        { "text-9", "Suggestions.InvalidText" },
        { "text-601", "Suggestions.InvalidText" },
        { "text-spaces", "Suggestions.InvalidText" },
        { "code-2001", "Suggestions.InvalidCode" },
        { "options-3", "Suggestions.InvalidOptions" },
        { "options-5", "Suggestions.InvalidOptions" },
        { "options-case-duplicate", "Suggestions.InvalidOptions" },
        { "option-empty", "Suggestions.InvalidOptions" },
        { "option-301", "Suggestions.InvalidOptions" },
        { "correct-0", "Suggestions.InvalidCorrectCount" },
        { "correct-4", "Suggestions.InvalidCorrectCount" },
        { "explanation-1501", "Suggestions.InvalidExplanation" },
        { "source-http", "Suggestions.InvalidSourceUrl" },
        { "source-relative", "Suggestions.InvalidSourceUrl" },
        { "source-501", "Suggestions.InvalidSourceUrl" },
        { "credential-bad", "Suggestions.InvalidCredential" },
        { "credential-other-sub", "Suggestions.IdentityMismatch" },
        { "email-unverified", "Suggestions.EmailUnverified" },
        { "email-missing", "Suggestions.EmailUnverified" },
    };

    [Theory]
    [MemberData(nameof(BadBodies))]
    public async Task Each_invalid_body_is_400_with_its_own_code_and_nothing_is_saved(string breakage, string code)
    {
        var (db, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        await api.SignInAsync("sub-2");
        var body = Body();
        Break(body, breakage);

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, body.ToJsonString());

        Assert.True(status == HttpStatusCode.BadRequest, $"{(int)status} {text}");
        Assert.Equal(code, JsonNode.Parse(text)!["code"]!.GetValue<string>());
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" """));
    }

    [Fact]
    public async Task The_fourth_pending_suggestion_of_a_person_is_TooManyPending_but_not_for_another_person()
    {
        var (_, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        var other = await api.SignInAsync("sub-2");

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString())).Status);
        }

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());
        var (otherStatus, _) = await api.SendAsync(HttpMethod.Post, Path, other, Body("sub-2|u2@example.com|1").ToJsonString());

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Suggestions.TooManyPending", JsonNode.Parse(text)!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Created, otherStatus);
    }

    [Fact]
    public async Task Only_pending_suggestions_count_toward_the_personal_limit()
    {
        var (db, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        for (var i = 0; i < 3; i++)
        {
            await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());
        }

        await PostgresFixture.ExecuteAsync(db, """UPDATE "QuestionSuggestions" SET "Status" = 'rejected', "RejectReason" = 'other' WHERE "Id" = (SELECT "Id" FROM "QuestionSuggestions" LIMIT 1)""");

        Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString())).Status);
    }

    [Fact]
    public async Task MaxPendingPerUser_from_configuration_overrides_the_default()
    {
        var (_, api) = await ApiAsync(new Dictionary<string, string?> { ["Suggestions:MaxPendingPerUser"] = "5" });
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");

        for (var i = 0; i < 5; i++)
        {
            var (created, text) = await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());
            Assert.True(created == HttpStatusCode.Created, $"#{i + 1}: {(int)created} {text}");
            api.Time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public async Task MaxPendingPerUser_5_makes_the_sixth_pending_TooManyPending()
    {
        // Environment variables Suggestions__MaxPendingPerUser reach the same key; the host maps "__" to ":".
        var (db, api) = await ApiAsync(new Dictionary<string, string?> { ["Suggestions:MaxPendingPerUser"] = "5" });
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        await SeedPendingAsync(db, "sub-1", 5);

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Suggestions.TooManyPending", JsonNode.Parse(text)!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Queue_is_full_at_MaxPendingTotal_counting_everyone()
    {
        var (_, api) = await ApiAsync(new Dictionary<string, string?> { ["Suggestions:MaxPendingTotal"] = "2" });
        await using var _ = api;
        var first = await api.SignInAsync("sub-1");
        var second = await api.SignInAsync("sub-2");

        Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, first, Body().ToJsonString())).Status);
        Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, second, Body("sub-2|u2@example.com|1").ToJsonString())).Status);
        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, second, Body("sub-2|u2@example.com|1").ToJsonString());

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Suggestions.QueueFull", JsonNode.Parse(text)!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Default_queue_limit_is_100_pending_in_total()
    {
        var (db, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        await api.SignInAsync("sub-filler");
        await SeedPendingAsync(db, "sub-filler", 99);

        Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString())).Status);
        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());

        Assert.Equal("Suggestions.QueueFull", JsonNode.Parse(text)!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [Fact]
    public async Task Body_over_32_KB_is_413_and_just_under_is_not()
    {
        var db = await CatalogDbAsync();
        await using var api = new AccountTestApi(
            db,
            services: collection =>
            {
                collection.RemoveAll<IGoogleIdTokenVerifier>();
                collection.AddSingleton<IGoogleIdTokenVerifier, SuggestionGoogleVerifier>();
            },
            kestrel: true);
        var token = await api.SignInAsync("sub-1");
        var big = Body();
        big["code"] = new string('x', 33 * 1024);
        var near = Body();
        near["code"] = new string('x', 31 * 1024);

        var (status, _) = await api.SendAsync(HttpMethod.Post, Path, token, big.ToJsonString());
        var (nearStatus, nearText) = await api.SendAsync(HttpMethod.Post, Path, token, near.ToJsonString());

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        // Under the limit the body is read and only the code length check rejects it.
        Assert.Equal(HttpStatusCode.BadRequest, nearStatus);
        Assert.Equal("Suggestions.InvalidCode", JsonNode.Parse(nearText)!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Sixth_request_in_a_minute_from_one_user_is_429_with_no_body_and_another_user_is_not_limited()
    {
        var (_, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        var other = await api.SignInAsync("sub-2");
        var bad = Body();
        bad["consent"] = false;

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Post, Path, token, bad.ToJsonString())).Status);
        }

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, bad.ToJsonString());
        Assert.Equal(HttpStatusCode.TooManyRequests, status);
        Assert.Equal("", text);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.SendAsync(HttpMethod.Post, Path, other, bad.ToJsonString())).Status);
        // A separate partition from the account policy.
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("never-issued")]
    public async Task Without_a_valid_bearer_it_is_401_with_no_body(string? token)
    {
        var (db, api) = await ApiAsync();
        await using var _ = api;

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("", text);
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" """));
    }

    [Fact]
    public async Task Without_a_client_id_a_valid_body_is_503_SignInDisabled_and_an_empty_credential_stays_CredentialRequired()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, CatalogSql);
        string token;
        await using (var signedIn = new AccountTestApi(db))
        {
            token = await signedIn.SignInAsync("sub-1");
        }

        // The real verifier this time: Google sign-in is off.
        await using var api = new AccountTestApi(
            db,
            services: collection =>
            {
                collection.RemoveAll<IGoogleIdTokenVerifier>();
                collection.AddSingleton<IGoogleIdTokenVerifier, Prepround.Infrastructure.Auth.GoogleIdTokenVerifier>();
            },
            settings: new Dictionary<string, string?> { ["Auth:Google:ClientId"] = "" });

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(AuthErrors.SignInDisabledCode, JsonNode.Parse(text)!["code"]!.GetValue<string>());

        var empty = Body();
        empty["credential"] = "";
        var (emptyStatus, emptyText) = await api.SendAsync(HttpMethod.Post, Path, token, empty.ToJsonString());
        Assert.Equal(HttpStatusCode.BadRequest, emptyStatus);
        Assert.Equal("Suggestions.CredentialRequired", JsonNode.Parse(emptyText)!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Without_a_client_id_any_non_empty_credential_is_503_even_with_an_invalid_body()
    {
        // Spec 5.8: "без Auth:Google:ClientId → 503 Auth.SignInDisabled (порожній credential і тоді дає CredentialRequired)";
        // the only exception named is the empty credential, as in 5.4.
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, CatalogSql);
        string token;
        await using (var signedIn = new AccountTestApi(db))
        {
            token = await signedIn.SignInAsync("sub-1");
        }

        await using var api = new AccountTestApi(
            db,
            services: collection =>
            {
                collection.RemoveAll<IGoogleIdTokenVerifier>();
                collection.AddSingleton<IGoogleIdTokenVerifier, Prepround.Infrastructure.Auth.GoogleIdTokenVerifier>();
            },
            settings: new Dictionary<string, string?> { ["Auth:Google:ClientId"] = "" });
        var body = Body();
        body["topicId"] = "no-such-topic";

        var (status, text) = await api.SendAsync(HttpMethod.Post, Path, token, body.ToJsonString());

        Assert.True(status == HttpStatusCode.ServiceUnavailable, $"{(int)status} {text}");
    }

    [Fact]
    public async Task IsAdmin_is_true_only_for_a_configured_sub()
    {
        var (_, api) = await ApiAsync(new Dictionary<string, string?> { ["Admin:GoogleSubjects:0"] = "sub-admin" });
        await using var _ = api;
        var admin = await api.SignInAsync("sub-admin");
        var user = await api.SignInAsync("sub-user");

        Assert.True((await api.OkAsync(HttpMethod.Get, "/api/me", admin))["isAdmin"]!.GetValue<bool>());
        Assert.False((await api.OkAsync(HttpMethod.Get, "/api/me", user))["isAdmin"]!.GetValue<bool>());
    }

    [Fact]
    public async Task IsAdmin_is_false_for_everyone_with_the_empty_list()
    {
        var (_, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-admin");

        Assert.False((await api.OkAsync(HttpMethod.Get, "/api/me", token))["isAdmin"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Export_lists_own_suggestions_oldest_first_with_email_and_not_those_of_others()
    {
        var (_, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        var other = await api.SignInAsync("sub-2");
        var first = Body();
        first["text"] = "Перша пропозиція питання?";
        Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, token, first.ToJsonString())).Status);
        api.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Created, (await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString())).Status);
        await api.SendAsync(HttpMethod.Post, Path, other, Body("sub-2|u2@example.com|1").ToJsonString());

        var export = await api.OkAsync(HttpMethod.Get, "/api/me/export", token);

        var suggestions = export["suggestions"]!.AsArray();
        Assert.Equal(2, suggestions.Count);
        var oldest = suggestions[0]!.AsObject();
        Assert.Equal("Перша пропозиція питання?", oldest["text"]!.GetValue<string>());
        Assert.Equal("u1@example.com", oldest["email"]!.GetValue<string>());
        Assert.Equal("pending", oldest["status"]!.GetValue<string>());
        Assert.Equal("t-sql", oldest["topicId"]!.GetValue<string>());
        Assert.Equal(4, oldest["options"]!.AsArray().Count);
        Assert.Equal(["text", "isCorrect"], oldest["options"]![0]!.AsObject().Select(pair => pair.Key).ToArray());
        Assert.True(AccountTestApi.Start < suggestions[1]!["createdAt"]!.GetValue<DateTimeOffset>());
        Assert.DoesNotContain("u2@example.com", export.ToJsonString());
    }

    [Fact]
    public async Task Export_suggestion_has_the_fields_of_spec_5_9_plus_email()
    {
        var (_, api) = await ApiAsync();
        await using var _ = api;
        var token = await api.SignInAsync("sub-1");
        await api.SendAsync(HttpMethod.Post, Path, token, Body().ToJsonString());

        var export = await api.OkAsync(HttpMethod.Get, "/api/me/export", token);

        // Spec 5.5: "поля як у 5.9 плюс email"; 5.9 lists these.
        string[] expected =
        [
            "id", "createdAt", "status", "topicId", "levelId", "language", "text", "code", "options", "explanation",
            "sourceUrl", "rejectReason", "reviewNote", "publishedQuestionId", "reviewedAt", "publishedAt", "mailPending",
            "email",
        ];
        var keys = export["suggestions"]![0]!.AsObject().Select(pair => pair.Key).Order().ToArray();
        Assert.Equal(expected.Order().ToArray(), keys);
    }

    private async Task<string> CatalogDbAsync()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, CatalogSql);
        return db;
    }

    private async Task<(string Db, AccountTestApi Api)> ApiAsync(IReadOnlyDictionary<string, string?>? settings = null)
    {
        var db = await CatalogDbAsync();
        var api = new AccountTestApi(
            db,
            services: collection =>
            {
                collection.RemoveAll<IGoogleIdTokenVerifier>();
                collection.AddSingleton<IGoogleIdTokenVerifier, SuggestionGoogleVerifier>();
            },
            settings: settings);
        return (db, api);
    }

    /// <summary>Pending rows typed in SQL, so a limit can be reached without hitting the rate limit.</summary>
    private static Task SeedPendingAsync(string db, string subject, int count) => PostgresFixture.ExecuteAsync(db, $"""
        INSERT INTO "QuestionSuggestions" ("Id", "UserId", "TopicId", "LevelId", "Language", "Payload", "Status", "Email", "CreatedAt")
        SELECT gen_random_uuid(), i."UserId", 't-sql', 'lvl-1', 'uk',
               '{"{"}"Text": "seed text here", "Code": null, "Options": [], "Explanation": null, "SourceUrl": null{"}"}'::jsonb,
               'pending', 'seed@example.com', now()
        FROM "UserIdentities" i, generate_series(1, {count})
        WHERE i."Subject" = '{subject}'
        """);

    private static JsonObject Body(string credential = "sub-1|u1@example.com|1") => new()
    {
        ["credential"] = credential,
        ["topicId"] = "t-sql",
        ["levelId"] = "lvl-2",
        ["language"] = "uk",
        ["text"] = "Що повертає COUNT(*) для порожньої таблиці?",
        ["code"] = null,
        ["options"] = Options(("0", true), ("NULL", false), ("Помилку", false), ("1", false)),
        ["explanation"] = null,
        ["sourceUrl"] = "https://www.postgresql.org/docs/18/functions-aggregate.html",
        ["consent"] = true,
    };

    private static JsonArray Options(params (string Text, bool IsCorrect)[] options) =>
        new(options.Select(option => (JsonNode)new JsonObject { ["text"] = option.Text, ["isCorrect"] = option.IsCorrect }).ToArray());

    private static void Break(JsonObject body, string breakage)
    {
        switch (breakage)
        {
            case "credential-empty": body["credential"] = "  "; break;
            case "credential-missing": body.Remove("credential"); break;
            case "consent-false": body["consent"] = false; break;
            case "consent-missing": body.Remove("consent"); break;
            case "language-de": body["language"] = "de"; break;
            case "topic-unknown": body["topicId"] = "t-nope"; break;
            case "topic-inactive": body["topicId"] = "t-old"; break;
            case "level-unknown": body["levelId"] = "lvl-nope"; break;
            case "level-other-field": body["levelId"] = "lvl-x"; break;
            case "level-inactive": body["levelId"] = "lvl-old"; break;
            case "text-9": body["text"] = "  123456789  "; break;
            case "text-601": body["text"] = new string('т', 601); break;
            case "text-spaces": body["text"] = new string(' ', 20); break;
            case "code-2001": body["code"] = new string('c', 2001); break;
            case "options-3": body["options"] = Options(("a", true), ("b", false), ("c", false)); break;
            case "options-5": body["options"] = Options(("a", true), ("b", false), ("c", false), ("d", false), ("e", false)); break;
            case "options-case-duplicate": body["options"] = Options(("A", true), (" a ", false), ("c", false), ("d", false)); break;
            case "option-empty": body["options"] = Options(("a", true), ("   ", false), ("c", false), ("d", false)); break;
            case "option-301": body["options"] = Options((new string('a', 301), true), ("b", false), ("c", false), ("d", false)); break;
            case "correct-0": body["options"] = Options(("a", false), ("b", false), ("c", false), ("d", false)); break;
            case "correct-4": body["options"] = Options(("a", true), ("b", true), ("c", true), ("d", true)); break;
            case "explanation-1501": body["explanation"] = new string('e', 1501); break;
            case "source-http": body["sourceUrl"] = "http://www.postgresql.org/docs/"; break;
            case "source-relative": body["sourceUrl"] = "/docs/18/index.html"; break;
            case "source-501": body["sourceUrl"] = "https://example.com/" + new string('p', 501 - "https://example.com/".Length); break;
            case "credential-bad": body["credential"] = "bad"; break;
            case "credential-other-sub": body["credential"] = "sub-2|u2@example.com|1"; break;
            case "email-unverified": body["credential"] = "sub-1|u1@example.com|0"; break;
            case "email-missing": body["credential"] = "sub-1||1"; break;
            default: throw new ArgumentOutOfRangeException(nameof(breakage), breakage, null);
        }
    }

    private static Task<T> ScalarAsync<T>(string db, string sql) => AccountTestApi.ScalarAsync<T>(db, sql);
}

/// <summary>
/// Google faked as <c>sub|email|verified</c> (<c>1</c> = verified, empty email = none); a bare credential is a <c>sub</c>
/// without email, so sign-in keeps working; <c>bad</c> fails the check.
/// </summary>
internal sealed class SuggestionGoogleVerifier : IGoogleIdTokenVerifier
{
    public Task<Result<GoogleIdentity>> VerifyAsync(string credential, CancellationToken cancellationToken)
    {
        if (credential == "bad")
        {
            return Task.FromResult(Result.Failure<GoogleIdentity>(AuthErrors.InvalidCredential));
        }

        var parts = credential.Split('|');
        var email = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        var verified = parts.Length > 2 && parts[2] == "1";
        return Task.FromResult(Result.Success(new GoogleIdentity(parts[0], email, verified)));
    }
}
