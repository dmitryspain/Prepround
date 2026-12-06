using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Prepround.Application.Accounts;

namespace Prepround.Tests.Api;

/// <summary>
/// The API on a test database with Google faked (the credential text is the <c>sub</c>), a manual clock and a seeded
/// Random, for tests that need signed-in users (PRP-052).
/// </summary>
internal sealed class AccountTestApi : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly string _db;

    public AccountTestApi(
        string db,
        int seed = 1,
        Action<IServiceCollection>? services = null,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool kestrel = false)
    {
        _db = db;
        Time = new ManualTimeProvider(Start);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting(ApiFactory.ConnectionStringKey, db);
            foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(collection =>
            {
                collection.RemoveAll<IGoogleIdTokenVerifier>();
                collection.AddSingleton<IGoogleIdTokenVerifier, FakeGoogleVerifier>();
                collection.RemoveAll<TimeProvider>();
                collection.AddSingleton<TimeProvider>(Time);
                collection.RemoveAll<Random>();
                collection.AddSingleton(new Random(seed));
                services?.Invoke(collection);
            });
        });
        // Kestrel enforces request body limits (413); TestServer does not.
        if (kestrel)
        {
            _factory.UseKestrel(0);
        }

        _client = _factory.CreateClient();
    }

    public ManualTimeProvider Time { get; }

    public IServiceProvider Services => _factory.Services;

    public async Task<string> SignInAsync(string subject)
    {
        var (status, body) = await SendAsync(HttpMethod.Post, "/api/auth/google", null, new JsonObject { ["credential"] = subject }.ToJsonString());
        Assert.Equal(HttpStatusCode.OK, status);
        return JsonNode.Parse(body)!["token"]!.GetValue<string>();
    }

    public async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpMethod method, string path, string? token, string? json = null, IReadOnlyDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(method, path);
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A 200 with a JSON object body.</summary>
    public async Task<JsonObject> OkAsync(HttpMethod method, string path, string? token, string? json = null)
    {
        var (status, body) = await SendAsync(method, path, token, json);
        Assert.True(status == HttpStatusCode.OK, $"{method} {path}: {(int)status} {body}");
        return JsonNode.Parse(body)!.AsObject();
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();

        // Every test has its own database, so its idle pooled connections would otherwise stay open for minutes and,
        // added up over the collection, exhaust max_connections of the shared container.
        await using var connection = new NpgsqlConnection(_db);
        NpgsqlConnection.ClearPool(connection);
    }
}
