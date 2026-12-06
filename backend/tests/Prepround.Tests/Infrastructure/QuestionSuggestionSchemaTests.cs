using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Prepround.Domain.Suggestions;

namespace Prepround.Tests.Infrastructure;

/// <summary>
/// PRP-073, ADR 009: the <c>QuestionSuggestions</c> table on a Testcontainers Postgres — check constraints built from the
/// domain lists, the account link (SET NULL since PRP-080), the jsonb payload and the migration over an existing schema.
/// </summary>
[Collection(PostgresCollection.Name)]
public class QuestionSuggestionSchemaTests(PostgresFixture postgres)
{
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Theory]
    [InlineData("Status", "'draft'", "CK_QuestionSuggestions_Status")]
    [InlineData("MailPending", "'draft'", "CK_QuestionSuggestions_MailPending")]
    [InlineData("RejectReason", "'spam'", "CK_QuestionSuggestions_RejectReason")]
    public async Task Unknown_value_typed_in_sql_is_rejected_by_the_check_constraint(string column, string value, string constraint)
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, InsertUserSql(UserId));

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            PostgresFixture.ExecuteAsync(db, InsertSuggestionSql(UserId, (column, value))));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal(constraint, error.ConstraintName);
    }

    [Fact]
    public async Task Every_known_status_and_reason_is_accepted()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, InsertUserSql(UserId));

        foreach (var status in SuggestionStatuses.All)
        {
            await PostgresFixture.ExecuteAsync(db, InsertSuggestionSql(UserId, ("Status", $"'{status}'"), ("MailPending", $"'{status}'")));
        }

        foreach (var reason in RejectReasons.All)
        {
            await PostgresFixture.ExecuteAsync(db, InsertSuggestionSql(UserId, ("Status", "'rejected'"), ("RejectReason", $"'{reason}'")));
        }

        Assert.Equal(
            (long)(SuggestionStatuses.All.Count + RejectReasons.All.Count),
            await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" """));
    }

    [Fact]
    public async Task Deleting_a_user_unlinks_only_their_suggestions()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, InsertUserSql(UserId) + InsertUserSql(OtherId)
            + InsertSuggestionSql(UserId) + InsertSuggestionSql(UserId) + InsertSuggestionSql(OtherId));

        await PostgresFixture.ExecuteAsync(db, $"""DELETE FROM "Users" WHERE "Id" = '{UserId}'""");

        Assert.Equal(0L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "QuestionSuggestions" WHERE "UserId" = '{UserId}'"""));
        // PRP-080 (ADR 009, section 4): the rows stay, the foreign key only clears the link.
        Assert.Equal(2L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" WHERE "UserId" IS NULL"""));
        Assert.Equal(1L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "QuestionSuggestions" WHERE "UserId" = '{OtherId}'"""));
    }

    [Fact]
    public async Task Suggestion_of_a_missing_user_is_rejected()
    {
        var db = await postgres.CreateDatabaseAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(db, InsertSuggestionSql(UserId)));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }

    [Fact]
    public async Task Payload_round_trips_through_jsonb_camel_case_without_null_fields()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, InsertUserSql(UserId));
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var payload = new SuggestionPayload(
            "Що поверне запит?",
            null,
            [new("1", true), new("2", false), new("3", true), new("4", false)],
            null,
            "https://www.postgresql.org/docs/current/");

        await using (var context = PostgresFixture.CreateContext(db))
        {
            var suggestion = new QuestionSuggestion(id, UserId, "sql", "level-b", "uk", payload, "person@example.com", DateTimeOffset.UtcNow);
            suggestion.Approve(DateTimeOffset.UtcNow);
            context.QuestionSuggestions.Add(suggestion);
            await context.SaveChangesAsync(ct);
        }

        var json = await ScalarAsync<string>(db, $"""SELECT "Payload"::text FROM "QuestionSuggestions" WHERE "Id" = '{id}'""");
        Assert.Contains("\"isCorrect\": true", json);
        Assert.Contains("\"sourceUrl\":", json);
        Assert.DoesNotContain("\"code\"", json);
        Assert.DoesNotContain("\"explanation\"", json);
        Assert.DoesNotContain("IsCorrect", json);

        await using (var context = PostgresFixture.CreateContext(db))
        {
            var loaded = await context.QuestionSuggestions.SingleAsync(suggestion => suggestion.Id == id, ct);
            Assert.Equal(payload.Text, loaded.Payload.Text);
            Assert.Null(loaded.Payload.Code);
            Assert.Null(loaded.Payload.Explanation);
            Assert.Equal(payload.SourceUrl, loaded.Payload.SourceUrl);
            Assert.Equal(payload.Options, loaded.Payload.Options);
            Assert.Equal(SuggestionStatuses.Approved, loaded.Status);
            Assert.Equal(SuggestionStatuses.Approved, loaded.MailPending);

            // A state change after loading saves without touching the payload.
            Assert.True(loaded.MarkMailSent().IsSuccess);
            await context.SaveChangesAsync(ct);
        }

        Assert.Equal(json, await ScalarAsync<string>(db, $"""SELECT "Payload"::text FROM "QuestionSuggestions" WHERE "Id" = '{id}'"""));
        Assert.True(await ScalarAsync<bool>(db, $"""SELECT "MailPending" IS NULL FROM "QuestionSuggestions" WHERE "Id" = '{id}'"""));
    }

    [Fact]
    public async Task Migration_applies_over_an_existing_schema_with_accounts_and_keeps_their_rows()
    {
        var db = await postgres.CreateDatabaseAsync(migrate: false);
        var ct = TestContext.Current.CancellationToken;
        await using var context = PostgresFixture.CreateContext(db);
        var migrations = context.Database.GetMigrations().ToList();
        var migrator = context.GetService<IMigrator>();

        // The schema right before PRP-073; later migrations (PRP-080) apply on top in the same run.
        var beforeSuggestions = migrations.FindIndex(migration => migration.EndsWith("_QuestionSuggestions")) - 1;
        await migrator.MigrateAsync(migrations[beforeSuggestions], cancellationToken: ct);
        Assert.Equal(0L, await ScalarAsync<long>(db, "SELECT count(*) FROM pg_tables WHERE tablename = 'QuestionSuggestions'"));
        await PostgresFixture.ExecuteAsync(db, InsertUserSql(UserId));

        await context.Database.MigrateAsync(ct);

        Assert.Empty(await context.Database.GetPendingMigrationsAsync(ct));
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
        await PostgresFixture.ExecuteAsync(db, InsertSuggestionSql(UserId));
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" """));
    }

    private static string InsertUserSql(Guid id) =>
        $"""INSERT INTO "Users" ("Id", "CreatedAt", "LastSeenAt") VALUES ('{id}', now(), now());""";

    private static string InsertSuggestionSql(Guid userId, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>
        {
            ["Id"] = "gen_random_uuid()",
            ["UserId"] = $"'{userId}'",
            ["TopicId"] = "'sql'",
            ["LevelId"] = "'level-b'",
            ["Language"] = "'uk'",
            ["Payload"] = """'{"text":"Що?","options":[]}'""",
            ["Status"] = "'pending'",
            ["Email"] = "'person@example.com'",
            ["CreatedAt"] = "now()",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"""
            INSERT INTO "QuestionSuggestions" ({string.Join(", ", values.Keys.Select(key => $"\"{key}\""))})
            VALUES ({string.Join(", ", values.Values)});
            """;
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }
}
