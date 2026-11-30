using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prepround.Application.Accounts;
using Prepround.Domain.Accounts;
using Prepround.Infrastructure;
using Prepround.Infrastructure.Repositories;
using Prepround.Tests.Infrastructure;
using static Prepround.Tests.Api.AccountTestApi;

namespace Prepround.Tests.Api;

/// <summary>
/// PRP-051 tails (2) and (3), closed in PRP-052: a first sign-in racing another one with the same <c>sub</c>, and an
/// account gone between authentication and the read. The race is made deterministic by a repository whose first lookup
/// misses the user the other request has just written.
/// </summary>
[Collection(PostgresCollection.Name)]
public class AccountRaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Sign_in_that_loses_the_identity_race_starts_over_and_gets_the_existing_account()
    {
        var db = await postgres.CreateDatabaseAsync();
        var race = new RaceSwitch();
        await using var api = new AccountTestApi(db, services: services =>
        {
            services.AddSingleton(race);
            services.RemoveAll<IAccountRepository>();
            services.AddScoped<IAccountRepository, StaleLookupAccountRepository>();
        });
        await api.SignInAsync("sub-1");
        api.Time.Advance(TimeSpan.FromHours(1));

        // The lookup misses the user, as for the slower of two first sign-ins: its insert hits the identity key.
        race.Armed = true;
        var (status, body) = await api.SendAsync(HttpMethod.Post, "/api/auth/google", null, """{"credential":"sub-1"}""");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(race.Armed);
        Assert.Equal(Start, JsonNode.Parse(body)!["user"]!["createdAt"]!.GetValue<DateTimeOffset>());
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
        Assert.Equal(2L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSessions" """));
        var token = JsonNode.Parse(body)!["token"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/me", token)).Status);
    }

    [Fact]
    public async Task Parallel_first_sign_ins_with_one_sub_all_succeed_with_one_account()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var api = new AccountTestApi(db);

        // Under the auth limit of 10 per minute per IP.
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            api.SendAsync(HttpMethod.Post, "/api/auth/google", null, """{"credential":"sub-1"}""")));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.Status));
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserIdentities" """));
        Assert.Equal(8L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSessions" """));
    }

    [Fact]
    public async Task Unique_violation_on_save_is_false_not_an_exception_and_drops_the_tracked_rows()
    {
        var db = await postgres.CreateDatabaseAsync();
        var now = DateTimeOffset.UtcNow;
        await using var first = PostgresFixture.CreateContext(db);
        await using var second = PostgresFixture.CreateContext(db);
        var winner = new AccountRepository(first);
        var loser = new AccountRepository(second);
        foreach (var repository in new[] { winner, loser })
        {
            var user = new User(Guid.CreateVersion7(), now);
            repository.AddUser(user);
            repository.AddIdentity(new UserIdentity(IdentityProviders.Google, "sub-1", user.Id, now));
        }

        Assert.True(await winner.TrySaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.False(await loser.TrySaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Empty(second.ChangeTracker.Entries());
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
        await using var pooled = new Npgsql.NpgsqlConnection(db);
        Npgsql.NpgsqlConnection.ClearPool(pooled);
    }

    [Fact]
    public async Task Account_without_its_identity_reads_as_gone_401_not_500()
    {
        // The state a deletion leaves between the two SELECTs of the old GetSummaryAsync: the session still passes.
        var db = await postgres.CreateDatabaseAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");

        await PostgresFixture.ExecuteAsync(db, """DELETE FROM "UserIdentities" """);

        foreach (var path in new[] { "/api/me", "/api/me/export" })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Get, path, token);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("", body);
        }
    }
}

internal sealed class RaceSwitch
{
    public volatile bool Armed;
}

/// <summary>The real repository, except that one armed lookup by identity misses: a read that ran before the other request committed.</summary>
internal sealed class StaleLookupAccountRepository(PreproundContext context, RaceSwitch race) : IAccountRepository
{
    private readonly AccountRepository _inner = new(context);

    public Task<User?> FindUserByIdentityAsync(string provider, string subject, CancellationToken cancellationToken)
    {
        if (race.Armed)
        {
            race.Armed = false;
            return Task.FromResult<User?>(null);
        }

        return _inner.FindUserByIdentityAsync(provider, subject, cancellationToken);
    }

    public Task<IReadOnlyList<UserSession>> GetSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        _inner.GetSessionsAsync(userId, cancellationToken);

    public void AddUser(User user) => _inner.AddUser(user);

    public void AddIdentity(UserIdentity identity) => _inner.AddIdentity(identity);

    public void AddSession(UserSession session) => _inner.AddSession(session);

    public void RemoveSessions(IEnumerable<UserSession> sessions) => _inner.RemoveSessions(sessions);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => _inner.TrySaveChangesAsync(cancellationToken);

    public Task<UserSession?> FindSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        _inner.FindSessionAsync(tokenHash, cancellationToken);

    public Task TouchSessionAsync(Guid sessionId, DateTimeOffset lastUsedAt, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        _inner.TouchSessionAsync(sessionId, lastUsedAt, expiresAt, cancellationToken);

    public Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken) =>
        _inner.DeleteSessionAsync(sessionId, cancellationToken);

    public Task<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken) =>
        _inner.DeleteUserAsync(userId, cancellationToken);

    public Task<AccountSummary?> GetSummaryAsync(Guid userId, CancellationToken cancellationToken) =>
        _inner.GetSummaryAsync(userId, cancellationToken);

    public Task<IReadOnlyList<Prepround.Domain.Accounts.TestResult>> GetResultsAsync(Guid userId, CancellationToken cancellationToken) =>
        _inner.GetResultsAsync(userId, cancellationToken);

    public Task<IReadOnlyList<string>> GetSeenQuestionIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        _inner.GetSeenQuestionIdsAsync(userId, cancellationToken);
}
