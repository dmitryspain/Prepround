using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prepround.Domain.Accounts;
using Prepround.Domain.Suggestions;

namespace Prepround.Tests.Infrastructure;

/// <summary>
/// The accounts schema and the grants of the API role (PRP-050, ADR 007 sections 3 and 4), on a Testcontainers Postgres
/// migrated from scratch. The grants script runs exactly as the owner runs it in Neon.
/// </summary>
[Collection(PostgresCollection.Name)]
public class AccountsSchemaTests(PostgresFixture postgres)
{
    private const string AppRole = "prepround_app";

    /// <summary>The API writes accounts (ADR 007) and question suggestions (ADR 009); the catalog stays read only.</summary>
    private static readonly string?[] WritableNamespaces = [typeof(User).Namespace, typeof(QuestionSuggestion).Namespace];

    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Migrating_from_scratch_applies_every_migration_including_accounts()
    {
        var db = await postgres.CreateDatabaseAsync();
        var ct = TestContext.Current.CancellationToken;

        await using var context = PostgresFixture.CreateContext(db);
        var applied = (await context.Database.GetAppliedMigrationsAsync(ct)).ToList();

        Assert.Equal(context.Database.GetMigrations(), applied);
        Assert.Equal(8, applied.Count);
        Assert.EndsWith("_Accounts", applied[^5]);
        // PRP-062 (ADR 008): the question sources column came after the accounts.
        Assert.EndsWith("_QuestionSources", applied[^4]);
        // PRP-073 (ADR 009): question suggestions.
        Assert.EndsWith("_QuestionSuggestions", applied[^3]);
        // PRP-080 (ADR 009, section 4): suggestions outlive the account.
        Assert.EndsWith("_AnonymizeSuggestionsOnUserDelete", applied[^2]);
        // PRP-087 (ADR 010): theory articles and their texts.
        Assert.EndsWith("_TheoryArticles", applied[^1]);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(ct));
    }

    [Fact]
    public async Task Grants_script_run_twice_gives_write_to_accounts_and_suggestions_only_and_read_to_every_table()
    {
        var db = await postgres.CreateDatabaseAsync();
        await EnsureAppRoleAsync(db);

        // Twice in a row: the owner reruns it after every migration.
        await PostgresFixture.ExecuteAsync(db, await GrantsScriptAsync());
        await PostgresFixture.ExecuteAsync(db, await GrantsScriptAsync());

        await using var context = PostgresFixture.CreateContext(db);
        var tables = context.Model.GetEntityTypes()
            .Select(entity => (Table: entity.GetTableName()!, Writable: WritableNamespaces.Contains(entity.ClrType.Namespace)))
            .ToList();

        // Guards the split itself: a refactoring that moves the account entities must not make every table read only.
        Assert.Equal(
            ["QuestionSuggestions", "TestResults", "UserIdentities", "UserSeenQuestions", "UserSessions", "Users"],
            tables.Where(table => table.Writable).Select(table => table.Table).Order(StringComparer.Ordinal));
        // PRP-087: the theory tables are read-only catalog, checked by the loop below like the rest of it.
        Assert.Contains(("TheoryArticles", false), tables);
        Assert.Contains(("TheoryArticleContents", false), tables);

        foreach (var (table, writable) in tables.Append((Table: "__EFMigrationsHistory", Writable: false)))
        {
            Assert.True(await HasTablePrivilegeAsync(db, table, "SELECT"), $"SELECT on {table}");
            foreach (var privilege in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                Assert.True(
                    writable == await HasTablePrivilegeAsync(db, table, privilege),
                    $"{privilege} on {table}: expected {writable}");
            }
        }

        Assert.True(await ScalarAsync<bool>(db, $"SELECT has_sequence_privilege('{AppRole}', '\"TestResults_Id_seq\"', 'USAGE')"));
        Assert.True(await ScalarAsync<bool>(db, $"SELECT has_database_privilege('{AppRole}', current_database(), 'CONNECT')"));
    }

    [Fact]
    public async Task App_role_writes_every_accounts_table_but_cannot_change_the_catalog()
    {
        var db = await postgres.CreateDatabaseAsync();
        await EnsureAppRoleAsync(db);
        await PostgresFixture.ExecuteAsync(db, await GrantsScriptAsync());

        // Same session as the role: identity values come from the sequence the role only has USAGE on.
        await PostgresFixture.ExecuteAsync(db, $"""
            SET ROLE {AppRole};
            {SeedUserWithEverythingSql}
            UPDATE "Users" SET "LastSeenAt" = now() WHERE "Id" = '{UserId}';
            """);
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" WHERE "Id" IS NOT NULL"""));
        Assert.Equal("user", await ScalarAsync<string>(db, $"""SELECT "Role" FROM "Users" WHERE "Id" = '{UserId}'"""));

        var denied = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(db, $"""
            SET ROLE {AppRole};
            INSERT INTO "Fields" ("Id", "Title", "IsActive") VALUES ('x', 'X', true);
            """));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    [Fact]
    public async Task Deleting_a_user_removes_identities_sessions_results_and_seen_questions()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, SeedUserWithEverythingSql);
        foreach (var table in DependentTables)
        {
            Assert.Equal(1L, await ScalarAsync<long>(db, $"SELECT count(*) FROM \"{table}\""));
        }

        await PostgresFixture.ExecuteAsync(db, """DELETE FROM "Users" """);

        foreach (var table in DependentTables)
        {
            Assert.Equal(0L, await ScalarAsync<long>(db, $"SELECT count(*) FROM \"{table}\""));
        }
    }

    [Fact]
    public async Task Unknown_role_is_rejected_by_the_check_constraint()
    {
        var db = await postgres.CreateDatabaseAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(db, $"""
            INSERT INTO "Users" ("Id", "Role", "CreatedAt", "LastSeenAt") VALUES ('{UserId}', 'root', now(), now());
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("CK_Users_Role", error.ConstraintName);
    }

    [Fact]
    public async Task Every_known_role_is_accepted()
    {
        var db = await postgres.CreateDatabaseAsync();

        foreach (var role in UserRoles.All)
        {
            await PostgresFixture.ExecuteAsync(db, $"""
                INSERT INTO "Users" ("Id", "Role", "CreatedAt", "LastSeenAt") VALUES (gen_random_uuid(), '{role}', now(), now());
                """);
        }

        Assert.Equal((long)UserRoles.All.Count, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
    }

    [Fact]
    public async Task Same_client_id_twice_for_one_user_is_rejected_but_allowed_for_another_user()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, SeedUserWithEverythingSql);
        var other = Guid.NewGuid();
        await PostgresFixture.ExecuteAsync(db, $"""
            INSERT INTO "Users" ("Id", "CreatedAt", "LastSeenAt") VALUES ('{other}', now(), now());
            {InsertResultSql(other)}
            """);

        var error = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(db, InsertResultSql(UserId)));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }

    [Fact]
    public async Task Same_token_hash_in_two_sessions_is_rejected()
    {
        var db = await postgres.CreateDatabaseAsync();
        await PostgresFixture.ExecuteAsync(db, SeedUserWithEverythingSql);

        var error = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(db, $"""
            INSERT INTO "UserSessions" ("Id", "UserId", "TokenHash", "CreatedAt", "LastUsedAt", "ExpiresAt")
            VALUES (gen_random_uuid(), '{UserId}', '\x0102'::bytea, now(), now(), now() + interval '30 days');
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }

    private static readonly string[] DependentTables = ["UserIdentities", "UserSessions", "TestResults", "UserSeenQuestions"];

    /// <summary>A user (default role) with one row in each dependent table; the seen question id matches no question.</summary>
    private static string SeedUserWithEverythingSql => $"""
        INSERT INTO "Users" ("Id", "CreatedAt", "LastSeenAt") VALUES ('{UserId}', now(), now());
        INSERT INTO "UserIdentities" ("Provider", "Subject", "UserId", "CreatedAt") VALUES ('google', 'sub-1', '{UserId}', now());
        INSERT INTO "UserSessions" ("Id", "UserId", "TokenHash", "CreatedAt", "LastUsedAt", "ExpiresAt")
            VALUES (gen_random_uuid(), '{UserId}', '\x0102'::bytea, now(), now(), now() + interval '30 days');
        {InsertResultSql(UserId)}
        INSERT INTO "UserSeenQuestions" ("UserId", "QuestionId") VALUES ('{UserId}', 'no-such-question-001');
        """;

    private static string InsertResultSql(Guid userId) => $"""
        INSERT INTO "TestResults"
            ("UserId", "ClientId", "FinishedAt", "FieldId", "Setup", "Correct", "Total", "Percent", "ElapsedMs", "Topics", "Answers", "CreatedAt")
            VALUES ('{userId}', 1732960000000, now(), 'it', '{"{}"}', 3, 4, 75, 61000, '[]', '[]', now());
        """;

    /// <summary>The role is cluster-wide and the container is shared, so it is created once and only if missing.</summary>
    private static Task EnsureAppRoleAsync(string connectionString) => PostgresFixture.ExecuteAsync(connectionString, $"""
        DO $$
        BEGIN
            IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{AppRole}') THEN
                CREATE ROLE {AppRole} LOGIN;
            END IF;
        EXCEPTION WHEN duplicate_object THEN NULL;
        END
        $$;
        """);

    private static Task<string> GrantsScriptAsync() =>
        File.ReadAllTextAsync(Path.Combine(BackendDirectory(), "deploy", "neon-app-role.sql"), TestContext.Current.CancellationToken);

    private static string BackendDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Prepround.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Prepround.slnx not found above the test output directory.");
    }

    private static Task<bool> HasTablePrivilegeAsync(string connectionString, string table, string privilege) =>
        ScalarAsync<bool>(connectionString, $"SELECT has_table_privilege('{AppRole}', '\"{table}\"', '{privilege}')");

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }
}
