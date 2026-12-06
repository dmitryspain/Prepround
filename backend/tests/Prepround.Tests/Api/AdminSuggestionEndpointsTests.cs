using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Prepround.Application.Abstractions;
using Prepround.Domain.Shared;
using Prepround.Infrastructure;
using Prepround.Infrastructure.Repositories;
using Prepround.Tests.Infrastructure;

namespace Prepround.Tests.Api;

/// <summary>
/// PRP-075, spec 5.9 and ADR 009 (sections 4–6): the <c>Admin</c> policy (<c>X-Admin-Key</c> or a configured
/// <c>sub</c>), <c>/api/admin/suggestions</c> and the status transitions with a recording fake mail sender.
/// </summary>
[Collection(PostgresCollection.Name)]
public class AdminSuggestionEndpointsTests(PostgresFixture postgres)
{
    private const string Path = "/api/admin/suggestions";
    private const string AdminKey = "test-admin-key-0123456789";
    private const string AdminSub = "sub-admin";
    private const string AuthorSub = "sub-author";
    private const string AuthorEmail = "author@example.com";

    private static readonly string AdminKeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AdminKey)));

    private static readonly IReadOnlyDictionary<string, string> KeyHeader =
        new Dictionary<string, string> { ["X-Admin-Key"] = AdminKey };

    private const string CatalogSql = """
        INSERT INTO "Fields" ("Id", "Title", "IsActive") VALUES ('f-it', 'IT', true);
        INSERT INTO "Levels" ("FieldId", "Id", "Title", "Rank", "IsActive") VALUES ('f-it', 'lvl-1', 'L1', 1, true);
        INSERT INTO "Topics" ("FieldId", "Id", "Title", "Description", "IsActive") VALUES ('f-it', 't-sql', 'SQL', 'd', true);
        INSERT INTO "Questions" ("Id", "FieldId", "TopicId", "LevelId", "Type", "Text", "Options", "Explanation", "UpdatedAt", "IsActive") VALUES
          ('q-active', 'f-it', 't-sql', 'lvl-1', 'single', 'Q?', '[]', 'E', now(), true),
          ('q-inactive', 'f-it', 't-sql', 'lvl-1', 'single', 'Q?', '[]', 'E', now(), false);
        """;

    // ---- Authorization ----

    [Fact]
    public async Task Right_key_is_200_and_wrong_or_empty_key_is_401_without_a_body()
    {
        var (_, api, _) = await ApiAsync();
        await using var _ = api;

        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader)).Status);

        foreach (var key in new[] { "wrong-key", "", AdminKeyHash })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Get, Path, null, headers: new Dictionary<string, string> { ["X-Admin-Key"] = key });
            Assert.True(status == HttpStatusCode.Unauthorized, $"key '{key}': {(int)status}");
            Assert.Equal(string.Empty, body);
        }

        var (none, noneBody) = await api.SendAsync(HttpMethod.Get, Path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, none);
        Assert.Equal(string.Empty, noneBody);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-hex-at-all")]
    public async Task Without_a_valid_configured_hash_even_the_right_key_is_401(string configured)
    {
        var (_, api, _) = await ApiAsync(keyHash: configured);
        await using var _ = api;

        var (status, body) = await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(string.Empty, body);
    }

    [Fact]
    public async Task Lowercase_configured_hash_is_accepted()
    {
        var (_, api, _) = await ApiAsync(keyHash: AdminKeyHash.ToLowerInvariant());
        await using var _ = api;

        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader)).Status);
    }

    [Fact]
    public async Task Admin_session_is_200_and_non_admin_session_is_403_without_a_body()
    {
        var (_, api, _) = await ApiAsync();
        await using var _ = api;
        var admin = await api.SignInAsync(AdminSub);
        var user = await api.SignInAsync("sub-user");

        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, Path, admin)).Status);
        var (status, body) = await api.SendAsync(HttpMethod.Get, Path, user);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(string.Empty, body);

        var (post, postBody) = await api.SendAsync(HttpMethod.Post, $"{Path}/{Guid.NewGuid()}/approve", user);
        Assert.Equal(HttpStatusCode.Forbidden, post);
        Assert.Equal(string.Empty, postBody);
    }

    [Fact]
    public async Task Key_with_a_non_admin_bearer_is_200_because_the_key_decides()
    {
        var (_, api, _) = await ApiAsync();
        await using var _ = api;
        var user = await api.SignInAsync("sub-user");

        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, Path, user, headers: KeyHeader)).Status);
    }

    [Fact]
    public async Task Admin_key_does_not_open_api_me()
    {
        var (_, api, _) = await ApiAsync();
        await using var _ = api;

        foreach (var path in new[] { "/api/me", "/api/me/export", "/api/me/results" })
        {
            var (status, _) = await api.SendAsync(HttpMethod.Get, path, null, headers: KeyHeader);
            Assert.True(status == HttpStatusCode.Unauthorized, $"{path}: {(int)status}");
        }
    }

    [Fact]
    public async Task Logs_carry_neither_the_key_nor_its_hash()
    {
        var logs = new ListLoggerProvider();
        var (_, api, _) = await ApiAsync(extra: collection => collection.AddSingleton<ILoggerProvider>(logs));
        await using var _ = api;

        await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader);
        await api.SendAsync(HttpMethod.Get, Path, null, headers: new Dictionary<string, string> { ["X-Admin-Key"] = "wrong-secret-key" });

        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, message =>
            message.Contains(AdminKey)
            || message.Contains("wrong-secret-key")
            || message.Contains(AdminKeyHash, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Sixty_first_request_in_a_minute_is_429()
    {
        var (_, api, _) = await ApiAsync();
        await using var _ = api;

        for (var i = 0; i < 60; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader)).Status);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader)).Status);
    }

    // ---- List ----

    [Fact]
    public async Task List_is_pending_by_default_oldest_first_without_email_and_with_the_spec_fields()
    {
        var (db, api, _) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var newer = await SeedAsync(db, minutesAgo: 1);
        var older = await SeedAsync(db, minutesAgo: 10);
        await SeedAsync(db, status: "approved", mailPending: "approved");

        var (status, body) = await api.SendAsync(HttpMethod.Get, Path, null, headers: KeyHeader);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AuthorEmail, body);
        var list = JsonNode.Parse(body)!["suggestions"]!.AsArray();
        Assert.Equal([older, newer], list.Select(item => item!["id"]!.GetValue<Guid>()).ToArray());
        string[] expected =
        [
            "id", "createdAt", "status", "topicId", "levelId", "language", "text", "code", "options", "explanation",
            "sourceUrl", "rejectReason", "reviewNote", "publishedQuestionId", "reviewedAt", "publishedAt", "mailPending",
        ];
        Assert.Equal(expected.Order().ToArray(), list[0]!.AsObject().Select(pair => pair.Key).Order().ToArray());
        Assert.Equal("seed text here", list[0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task List_filters_by_status_and_unknown_status_is_400_InvalidStatus()
    {
        var (db, api, _) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        await SeedAsync(db);
        var approved = await SeedAsync(db, status: "approved", mailPending: "approved");

        var list = await OkAsync(api, HttpMethod.Get, $"{Path}?status=approved");
        var item = Assert.Single(list["suggestions"]!.AsArray());
        Assert.Equal(approved, item!["id"]!.GetValue<Guid>());
        Assert.Equal("approved", item["mailPending"]!.GetValue<string>());

        foreach (var bad in new[] { "deleted", "PENDING" })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Get, $"{Path}?status={bad}", null, headers: KeyHeader);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("Suggestions.InvalidStatus", JsonNode.Parse(body)!["code"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task List_returns_at_most_200()
    {
        var (db, api, _) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        await SeedAsync(db, count: 201);

        var list = await OkAsync(api, HttpMethod.Get, Path);

        Assert.Equal(200, list["suggestions"]!.AsArray().Count);
    }

    // ---- Transitions and letters ----

    [Fact]
    public async Task Full_cycle_approve_publish_sends_two_letters_and_drops_the_email_after_the_last()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db);

        var approved = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/approve");
        Assert.Equal("approved", approved["status"]!.GetValue<string>());
        Assert.True(approved["mailSent"]!.GetValue<bool>());
        var letter = Assert.Single(mail.Sent);
        Assert.Equal(AuthorEmail, letter.Message.To);
        Assert.Equal($"{id}:approved", letter.Key);
        Assert.Equal(AuthorEmail, await EmailAsync(db, id));
        Assert.Null(await MailPendingAsync(db, id));

        foreach (var questionId in new[] { "q-missing", "q-inactive", "   " })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Post, $"{Path}/{id}/publish", null, Json(new JsonObject { ["questionId"] = questionId }), KeyHeader);
            Assert.True(status == HttpStatusCode.BadRequest, $"{questionId}: {(int)status} {body}");
            Assert.Equal("Suggestions.QuestionNotPublished", JsonNode.Parse(body)!["code"]!.GetValue<string>());
        }

        Assert.Single(mail.Sent);
        Assert.Equal("approved", await StatusAsync(db, id));

        var published = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/publish", Json(new JsonObject { ["questionId"] = "q-active" }));
        Assert.Equal("published", published["status"]!.GetValue<string>());
        Assert.True(published["mailSent"]!.GetValue<bool>());
        Assert.Equal(2, mail.Sent.Count);
        Assert.Equal($"{id}:published", mail.Sent.Last().Key);
        Assert.Null(await EmailAsync(db, id));
        Assert.Equal("q-active", await AccountTestApi.ScalarAsync<string>(db, $"""SELECT "PublishedQuestionId" FROM "QuestionSuggestions" WHERE "Id" = '{id}'"""));
    }

    [Fact]
    public async Task Reject_from_approved_sends_a_letter_and_drops_the_email()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db, status: "approved");

        var rejected = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/reject", Json(new JsonObject { ["reason"] = "incorrect", ["note"] = "  Див. документацію.  " }));

        Assert.Equal("rejected", rejected["status"]!.GetValue<string>());
        Assert.True(rejected["mailSent"]!.GetValue<bool>());
        Assert.Equal($"{id}:rejected", Assert.Single(mail.Sent).Key);
        Assert.Null(await EmailAsync(db, id));
        Assert.Equal("incorrect|Див. документацію.", await AccountTestApi.ScalarAsync<string>(db,
            $"""SELECT "RejectReason" || '|' || "ReviewNote" FROM "QuestionSuggestions" WHERE "Id" = '{id}'"""));
    }

    [Fact]
    public async Task Failed_mail_keeps_the_transition_and_the_email_and_notify_sends_it_later_with_the_same_key()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db);
        mail.Fail = true;

        var approved = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/approve");
        Assert.False(approved["mailSent"]!.GetValue<bool>());
        Assert.Equal("approved", await StatusAsync(db, id));
        Assert.Equal(AuthorEmail, await EmailAsync(db, id));

        var rejected = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/reject", Json(new JsonObject { ["reason"] = "duplicate" }));
        Assert.False(rejected["mailSent"]!.GetValue<bool>());
        Assert.Equal("rejected", await StatusAsync(db, id));
        Assert.Equal(AuthorEmail, await EmailAsync(db, id));
        var listed = Assert.Single((await OkAsync(api, HttpMethod.Get, $"{Path}?status=rejected"))["suggestions"]!.AsArray());
        Assert.Equal("rejected", listed!["mailPending"]!.GetValue<string>());

        var stillFailing = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/notify");
        Assert.False(stillFailing["mailSent"]!.GetValue<bool>());
        Assert.Equal("rejected", await MailPendingAsync(db, id));

        mail.Fail = false;
        var notified = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/notify");
        Assert.Equal("rejected", notified["status"]!.GetValue<string>());
        Assert.True(notified["mailSent"]!.GetValue<bool>());
        Assert.Equal([$"{id}:approved", $"{id}:rejected", $"{id}:rejected", $"{id}:rejected"], mail.Attempts.ToArray());
        Assert.Equal($"{id}:rejected", Assert.Single(mail.Sent).Key);
        Assert.Null(await EmailAsync(db, id));
        Assert.Null(await MailPendingAsync(db, id));

        var (again, body) = await api.SendAsync(HttpMethod.Post, $"{Path}/{id}/notify", null, headers: KeyHeader);
        Assert.Equal(HttpStatusCode.BadRequest, again);
        Assert.Equal("Suggestions.NothingToNotify", JsonNode.Parse(body)!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Notify_after_a_failed_approve_keeps_the_email_because_approve_is_not_final()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db);
        mail.Fail = true;
        await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/approve");

        mail.Fail = false;
        var notified = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/notify");

        Assert.True(notified["mailSent"]!.GetValue<bool>());
        Assert.Equal($"{id}:approved", Assert.Single(mail.Sent).Key);
        Assert.Equal(AuthorEmail, await EmailAsync(db, id));
        Assert.Null(await MailPendingAsync(db, id));
    }

    [Fact]
    public async Task Anonymized_suggestion_transitions_without_a_letter_and_has_nothing_to_notify()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        var id = await SeedAsync(db, anonymized: true);

        var approved = await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/approve");
        Assert.Equal("approved", approved["status"]!.GetValue<string>());
        Assert.False(approved["mailSent"]!.GetValue<bool>());
        Assert.Null(await MailPendingAsync(db, id));
        Assert.Empty(mail.Attempts);

        var (status, body) = await api.SendAsync(HttpMethod.Post, $"{Path}/{id}/notify", null, headers: KeyHeader);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Suggestions.NothingToNotify", JsonNode.Parse(body)!["code"]!.GetValue<string>());

        var listed = Assert.Single((await OkAsync(api, HttpMethod.Get, $"{Path}?status=approved"))["suggestions"]!.AsArray());
        Assert.Null(listed!["mailPending"]);
    }

    public static TheoryData<string, string, string, string?> BadTransitions => new()
    {
        { "approved", "approve", "Suggestions.InvalidTransition", null },
        { "rejected", "approve", "Suggestions.InvalidTransition", null },
        { "pending", "publish", "Suggestions.InvalidTransition", """{"questionId":"q-active"}""" },
        { "published", "publish", "Suggestions.InvalidTransition", """{"questionId":"q-active"}""" },
        { "rejected", "reject", "Suggestions.InvalidTransition", """{"reason":"other"}""" },
        { "published", "reject", "Suggestions.InvalidTransition", """{"reason":"other"}""" },
        { "pending", "reject", "Suggestions.InvalidReason", """{"reason":"boring"}""" },
        { "pending", "reject", "Suggestions.InvalidReason", """{}""" },
        { "pending", "reject", "Suggestions.InvalidNote", $$"""{"reason":"other","note":"{{new string('n', 501)}}"}""" },
        { "pending", "notify", "Suggestions.NothingToNotify", null },
    };

    [Theory]
    [MemberData(nameof(BadTransitions))]
    public async Task Forbidden_transition_or_bad_body_is_400_with_its_code_and_changes_nothing(
        string from, string action, string code, string? json)
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db, status: from);

        var (status, body) = await api.SendAsync(HttpMethod.Post, $"{Path}/{id}/{action}", null, json ?? "{}", KeyHeader);

        Assert.True(status == HttpStatusCode.BadRequest, $"{(int)status} {body}");
        Assert.Equal(code, JsonNode.Parse(body)!["code"]!.GetValue<string>());
        Assert.Equal(from, await StatusAsync(db, id));
        Assert.Empty(mail.Attempts);
    }

    [Fact]
    public async Task Note_of_500_characters_is_accepted()
    {
        var (db, api, _) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db);

        await OkAsync(api, HttpMethod.Post, $"{Path}/{id}/reject", Json(new JsonObject { ["reason"] = "off-topic", ["note"] = new string('n', 500) }));

        Assert.Equal("rejected", await StatusAsync(db, id));
    }

    [Fact]
    public async Task Unknown_id_is_404_NotFound_and_non_uuid_is_404_without_a_body()
    {
        var (_, api, _) = await ApiAsync();
        await using var _ = api;
        var unknown = Guid.NewGuid();

        foreach (var (action, json) in new[] { ("approve", "{}"), ("reject", """{"reason":"other"}"""), ("publish", """{"questionId":"q-active"}"""), ("notify", "{}") })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Post, $"{Path}/{unknown}/{action}", null, json, KeyHeader);
            Assert.True(status == HttpStatusCode.NotFound, $"{action}: {(int)status} {body}");
            Assert.Equal("Suggestions.NotFound", JsonNode.Parse(body)!["code"]!.GetValue<string>());

            var (bad, badBody) = await api.SendAsync(HttpMethod.Post, $"{Path}/not-a-uuid/{action}", null, json, KeyHeader);
            Assert.Equal(HttpStatusCode.NotFound, bad);
            Assert.Equal(string.Empty, badBody);
        }
    }

    [Fact]
    public async Task Two_concurrent_approves_make_one_transition_and_one_letter()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db);
        var ct = TestContext.Current.CancellationToken;

        // Hold the row so both requests reach the lock before either can change it.
        await using var holder = new NpgsqlConnection(db);
        await holder.OpenAsync(ct);
        await using var tx = await holder.BeginTransactionAsync(ct);
        await using (var command = new NpgsqlCommand($"""SELECT 1 FROM "QuestionSuggestions" WHERE "Id" = '{id}' FOR UPDATE""", holder, tx))
        {
            await command.ExecuteNonQueryAsync(ct);
        }

        var first = api.SendAsync(HttpMethod.Post, $"{Path}/{id}/approve", null, headers: KeyHeader);
        var second = api.SendAsync(HttpMethod.Post, $"{Path}/{id}/approve", null, headers: KeyHeader);
        await Task.Delay(500, ct);
        Assert.False(first.IsCompleted || second.IsCompleted, "Both approves must wait for the row lock.");
        await tx.CommitAsync(ct);

        var results = await Task.WhenAll(first, second);

        Assert.Single(results, result => result.Status == HttpStatusCode.OK);
        var loser = Assert.Single(results, result => result.Status == HttpStatusCode.BadRequest);
        Assert.Equal("Suggestions.InvalidTransition", JsonNode.Parse(loser.Body)!["code"]!.GetValue<string>());
        Assert.Single(mail.Attempts);
        Assert.Equal("approved", await StatusAsync(db, id));
    }

    /// <summary>
    /// ADR 009, section 4: after <c>DELETE /api/me</c> the suggestion has <c>UserId</c>, <c>Email</c> and
    /// <c>MailPending</c> all null. An approve that commits while the deletion has loaded the suggestions but not yet
    /// written them must not leave <c>MailPending</c> behind (EF writes only the columns it saw change).
    /// </summary>
    [Fact]
    public async Task Approve_committed_during_account_deletion_does_not_leave_mail_pending_on_the_anonymized_row()
    {
        var (db, api, mail) = await ApiAsync();
        await using var _ = api;
        await api.SignInAsync(AuthorSub);
        var id = await SeedAsync(db);
        var userId = await AccountTestApi.ScalarAsync<Guid>(db, $"""SELECT "UserId" FROM "UserIdentities" WHERE "Subject" = '{AuthorSub}'""");
        mail.Fail = true;

        var interceptor = new BeforeSuggestionUpdate(async () =>
        {
            var (status, body) = await api.SendAsync(HttpMethod.Post, $"{Path}/{id}/approve", null, headers: KeyHeader);
            Assert.True(status == HttpStatusCode.OK, $"{(int)status} {body}");
        });
        await using (var context = new PreproundContext(
            new DbContextOptionsBuilder<PreproundContext>().UseNpgsql(db).AddInterceptors(interceptor).Options))
        {
            Assert.True(await new AccountRepository(context).DeleteUserAsync(userId, TestContext.Current.CancellationToken));
        }

        Assert.True(interceptor.Ran, "The approve must run between loading and writing the suggestions.");
        Assert.Equal("approved|||", await AccountTestApi.ScalarAsync<string>(db,
            $"""SELECT "Status" || '|' || coalesce("UserId"::text, '') || '|' || coalesce("Email", '') || '|' || coalesce("MailPending", '') FROM "QuestionSuggestions" WHERE "Id" = '{id}'"""));
    }

    // ---- Helpers ----

    private async Task<(string Db, AccountTestApi Api, RecordingEmailSender Mail)> ApiAsync(
        string? keyHash = null, Action<IServiceCollection>? extra = null)
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, CatalogSql);
        var mail = new RecordingEmailSender();
        var api = new AccountTestApi(
            db,
            services: collection =>
            {
                collection.RemoveAll<IEmailSender>();
                collection.AddSingleton<IEmailSender>(mail);
                extra?.Invoke(collection);
            },
            settings: new Dictionary<string, string?>
            {
                ["Admin:GoogleSubjects:0"] = AdminSub,
                ["Admin:ApiKeySha256"] = keyHash ?? AdminKeyHash,
            });
        return (db, api, mail);
    }

    private static async Task<JsonObject> OkAsync(AccountTestApi api, HttpMethod method, string path, string? json = null)
    {
        var (status, body) = await api.SendAsync(method, path, null, json, KeyHeader);
        Assert.True(status == HttpStatusCode.OK, $"{method} {path}: {(int)status} {body}");
        return JsonNode.Parse(body)!.AsObject();
    }

    private static string Json(JsonObject body) => body.ToJsonString();

    /// <summary>Suggestions of <see cref="AuthorSub"/> (who must be signed in), or without a user when anonymized.</summary>
    private static async Task<Guid> SeedAsync(
        string db, string status = "pending", string? mailPending = null, int minutesAgo = 0, bool anonymized = false, int count = 1)
    {
        var id = Guid.NewGuid();
        var user = anonymized ? "NULL" : $"""(SELECT "UserId" FROM "UserIdentities" WHERE "Subject" = '{AuthorSub}')""";
        var email = anonymized ? "NULL" : $"'{AuthorEmail}'";
        var pending = mailPending is null ? "NULL" : $"'{mailPending}'";
        var reviewed = status == "pending" ? "NULL" : "now()";
        var reason = status == "rejected" ? "'other'" : "NULL";
        var published = status == "published" ? "'q-active'" : "NULL";
        var publishedAt = status == "published" ? "now()" : "NULL";
        await PostgresFixture.ExecuteAsync(db, $"""
            INSERT INTO "QuestionSuggestions" ("Id", "UserId", "TopicId", "LevelId", "Language", "Payload", "Status", "Email", "MailPending",
                "RejectReason", "PublishedQuestionId", "ReviewedAt", "PublishedAt", "CreatedAt")
            SELECT CASE WHEN n = 1 THEN '{id}'::uuid ELSE gen_random_uuid() END, {user}, 't-sql', 'lvl-1', 'uk',
                   '{"{"}"Text": "seed text here", "Code": null, "Options": [], "Explanation": null, "SourceUrl": null{"}"}'::jsonb,
                   '{status}', {email}, {pending}, {reason}, {published}, {reviewed}, {publishedAt},
                   now() - interval '{minutesAgo} minutes' + n * interval '1 millisecond'
            FROM generate_series(1, {count}) AS n
            """);
        return id;
    }

    private static Task<string> StatusAsync(string db, Guid id) =>
        AccountTestApi.ScalarAsync<string>(db, $"""SELECT "Status" FROM "QuestionSuggestions" WHERE "Id" = '{id}'""");

    private static async Task<string?> EmailAsync(string db, Guid id) =>
        await NullableAsync(db, $"""SELECT "Email" FROM "QuestionSuggestions" WHERE "Id" = '{id}'""");

    private static async Task<string?> MailPendingAsync(string db, Guid id) =>
        await NullableAsync(db, $"""SELECT "MailPending" FROM "QuestionSuggestions" WHERE "Id" = '{id}'""");

    private static async Task<string?> NullableAsync(string db, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(db);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(ct) as string;
    }
}

/// <summary>Records every attempt; <see cref="Fail"/> makes the next attempts fail like a mail outage.</summary>
internal sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<string> _attempts = new();
    private readonly ConcurrentQueue<(EmailMessage Message, string Key)> _sent = new();

    public volatile bool Fail;

    public IReadOnlyCollection<string> Attempts => _attempts;

    public IReadOnlyCollection<(EmailMessage Message, string Key)> Sent => _sent;

    public Task<Result> SendAsync(EmailMessage message, string idempotencyKey, CancellationToken cancellationToken)
    {
        _attempts.Enqueue(idempotencyKey);
        if (Fail)
        {
            return Task.FromResult(Result.Failure(MailErrors.Disabled));
        }

        _sent.Enqueue((message, idempotencyKey));
        return Task.FromResult(Result.Success());
    }
}

/// <summary>Runs a callback once, right before the first statement that updates <c>QuestionSuggestions</c>.</summary>
internal sealed class BeforeSuggestionUpdate(Func<Task> callback) : DbCommandInterceptor
{
    public bool Ran { get; private set; }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await MaybeRunAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await MaybeRunAsync(command);
        return result;
    }

    private async Task MaybeRunAsync(DbCommand command)
    {
        if (!Ran && command.CommandText.Contains("UPDATE \"QuestionSuggestions\""))
        {
            Ran = true;
            await callback();
        }
    }
}
