using Npgsql;
using Prepround.Domain.Suggestions;
using Prepround.Infrastructure.Repositories;

namespace Prepround.Tests.Infrastructure;

/// <summary>
/// PRP-080: an account deletion racing a suggestion submit never leaves a row with the email but without the user.
/// Each side is held open in a raw transaction, so the interleaving is deterministic.
/// </summary>
[Collection(PostgresCollection.Name)]
public class SuggestionDeleteRaceTests(PostgresFixture postgres)
{
    private static readonly Guid UserId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public async Task Delete_waits_for_an_uncommitted_submit_and_then_anonymizes_it()
    {
        var db = await postgres.CreateDatabaseAsync();
        var ct = TestContext.Current.CancellationToken;
        await PostgresFixture.ExecuteAsync(db, InsertUserSql);

        // The submit has inserted (holding KEY SHARE on the user row) but not committed yet.
        await using var submit = new NpgsqlConnection(db);
        await submit.OpenAsync(ct);
        await using var submitTx = await submit.BeginTransactionAsync(ct);
        await using (var insert = new NpgsqlCommand(InsertSuggestionSql, submit, submitTx))
        {
            await insert.ExecuteNonQueryAsync(ct);
        }

        await using var context = PostgresFixture.CreateContext(db);
        var delete = new AccountRepository(context).DeleteUserAsync(UserId, ct);
        await Task.Delay(500, ct);
        Assert.False(delete.IsCompleted, "The delete must wait for the submit's lock on the user row.");

        await submitTx.CommitAsync(ct);
        Assert.True(await delete);

        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" """));
        Assert.Equal(1L, await ScalarAsync<long>(db,
            """SELECT count(*) FROM "QuestionSuggestions" WHERE "UserId" IS NULL AND "Email" IS NULL AND "MailPending" IS NULL"""));
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
    }

    [Fact]
    public async Task Submit_waits_for_an_uncommitted_delete_and_then_is_refused_without_a_row()
    {
        var db = await postgres.CreateDatabaseAsync();
        var ct = TestContext.Current.CancellationToken;
        await PostgresFixture.ExecuteAsync(db, InsertUserSql);

        // The delete has locked and removed the user row but not committed yet.
        await using var deleting = new NpgsqlConnection(db);
        await deleting.OpenAsync(ct);
        await using var deleteTx = await deleting.BeginTransactionAsync(ct);
        await using (var command = new NpgsqlCommand(
            $"""SELECT "Id" FROM "Users" WHERE "Id" = '{UserId}' FOR UPDATE; DELETE FROM "Users" WHERE "Id" = '{UserId}';""",
            deleting,
            deleteTx))
        {
            await command.ExecuteNonQueryAsync(ct);
        }

        await using var context = PostgresFixture.CreateContext(db);
        var suggestion = new QuestionSuggestion(
            Guid.NewGuid(),
            UserId,
            "sql",
            "level-b",
            "uk",
            new SuggestionPayload("Що?", null, [new("1", true), new("2", false)], null, null),
            "person@example.com",
            DateTimeOffset.UtcNow);
        var submit = new SuggestionRepository(context).TryAddAsync(suggestion, ct);
        await Task.Delay(500, ct);
        Assert.False(submit.IsCompleted, "The submit must wait for the delete's lock on the user row.");

        await deleteTx.CommitAsync(ct);
        Assert.False(await submit);

        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "QuestionSuggestions" """));
    }

    private static string InsertUserSql =>
        $"""INSERT INTO "Users" ("Id", "CreatedAt", "LastSeenAt") VALUES ('{UserId}', now(), now());""";

    private static string InsertSuggestionSql =>
        $"""
        INSERT INTO "QuestionSuggestions" ("Id", "UserId", "TopicId", "LevelId", "Language", "Payload", "Status", "Email", "MailPending", "CreatedAt")
        VALUES (gen_random_uuid(), '{UserId}', 'sql', 'level-b', 'uk', '{"{"}"text":"Що?","options":[]{"}"}', 'approved', 'person@example.com', 'approved', now());
        """;

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }
}
