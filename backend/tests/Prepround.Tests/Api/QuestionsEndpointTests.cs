using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Prepround.Application;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Content.Import;
using Prepround.Infrastructure;
using Prepround.Tests.Infrastructure;

namespace Prepround.Tests.Api;

/// <summary>
/// <c>GET /api/questions</c> (PRP-064, spec 5.7) through the real API on a Testcontainers Postgres filled by the real
/// import of <see cref="TranslatedContent"/>: alpha-001..010 have English, alpha-011/012 and the whole beta do not.
/// </summary>
[Collection(PostgresCollection.Name)]
public class QuestionsEndpointTests(PostgresFixture postgres)
{
    private const string BetaFile = "it/topics/beta.yaml";

    [Fact]
    public async Task Duplicates_unknown_and_deactivated_ids_leave_the_known_ones_once_in_request_order()
    {
        var root = Directory.CreateTempSubdirectory("prepround-questions-content-").FullName;
        try
        {
            TranslatedContent.WriteTo(root);
            var db = await postgres.CreateDatabaseAsync();
            await ImportAsync(db, root, includeDrafts: true);
            // beta becomes a draft: without --include-drafts the import deactivates its questions (the topic stays).
            // gamma leaves the files: the import deactivates the topic and every question of it.
            var beta = Path.Combine(root, BetaFile);
            File.WriteAllText(beta, File.ReadAllText(beta).Replace("draft_en: true\n", "draft: true\ndraft_en: true\n", StringComparison.Ordinal));
            File.Delete(Path.Combine(root, "it", "topics", "gamma.yaml"));
            var field = Path.Combine(root, "it", "field.yaml");
            File.WriteAllText(field, File.ReadAllText(field).Replace("[alpha, beta, gamma]", "[alpha, beta]", StringComparison.Ordinal));
            await ImportAsync(db, root, includeDrafts: false);

            await using (var context = PostgresFixture.CreateContext(db))
            {
                var ct = TestContext.Current.CancellationToken;
                Assert.False((await context.Topics.SingleAsync(topic => topic.Id == "gamma", ct)).IsActive);
                Assert.Empty(await context.Questions.Where(question => question.TopicId == "beta" && question.IsActive).ToListAsync(ct));
                // The invariant the endpoint relies on instead of checking topics: no active question in an inactive topic.
                var inactiveTopics = await context.Topics.Where(topic => !topic.IsActive).Select(topic => topic.Id).ToListAsync(ct);
                Assert.Equal(["gamma"], inactiveTopics);
                Assert.Empty(await context.Questions
                    .Where(question => question.IsActive && inactiveTopics.Contains(question.TopicId)).ToListAsync(ct));
            }

            await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db });
            using var client = factory.CreateClient();

            var (status, body) = await GetAsync(client,
                "/api/questions?ids=alpha-005&ids=alpha-002&ids=alpha-005&ids=nope-001&ids=beta-001&ids=gamma-003&ids=alpha-002");

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(["alpha-005", "alpha-002"], Questions(body).Select(question => Str(question, "id")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task English_gives_translations_and_ukrainian_for_an_untranslated_question_with_options_in_file_order()
    {
        var db = await TranslatedDatabaseAsync();
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db });
        using var client = factory.CreateClient();

        var (status, body) = await GetAsync(client, "/api/questions?ids=alpha-003&ids=alpha-012&ids=beta-002&lang=en");

        Assert.Equal(HttpStatusCode.OK, status);
        var questions = Questions(body);
        Assert.Equal(["alpha-003", "alpha-012", "beta-002"], questions.Select(question => Str(question, "id")));
        Assert.Equal(
            ["id", "topicId", "levelId", "type", "text", "code", "options", "explanation", "sources", "updatedAt"],
            questions[0].Select(pair => pair.Key));

        var translated = questions[0];
        Assert.Equal(("Question alpha-003?", "Explanation of alpha-003."), (Str(translated, "text"), Str(translated, "explanation")));
        Assert.Equal(("alpha", "junior", "single"), (Str(translated, "topicId"), Str(translated, "levelId"), Str(translated, "type")));
        Assert.Equal("""{"lang":"csharp","source":"var answer = 3;"}""", translated["code"]!.ToJsonString());
        Assert.Equal(
            [(0, "Option alpha-003-0", false), (1, "Option alpha-003-1", false), (2, "Option alpha-003-2", false), (3, "Option alpha-003-3", true)],
            Options(translated));
        Assert.Equal("""["https://example.org/alpha-003/a"]""", translated["sources"]!.ToJsonString());
        Assert.EndsWith("+00:00", Str(translated, "updatedAt"), StringComparison.Ordinal);

        // alpha-012 has no English: Ukrainian texts, the same multiple answer (keys 0 and 1), code and sources.
        var fallback = questions[1];
        Assert.Equal(("Питання alpha-012?", "Пояснення до alpha-012."), (Str(fallback, "text"), Str(fallback, "explanation")));
        Assert.Equal(
            [(0, "Варіант alpha-012-0", true), (1, "Варіант alpha-012-1", true), (2, "Варіант alpha-012-2", false), (3, "Варіант alpha-012-3", false)],
            Options(fallback));
        Assert.Equal("multiple", Str(fallback, "type"));
        Assert.Equal("""["https://example.org/alpha-012/b","https://example.org/alpha-012/a"]""", fallback["sources"]!.ToJsonString());
        Assert.Equal("Питання beta-002?", Str(questions[2], "text"));
        Assert.Null(questions[2]["code"]);
    }

    [Theory]
    [InlineData("/api/questions", "Questions.IdsRequired")]
    [InlineData("/api/questions?lang=en", "Questions.IdsRequired")]
    [InlineData("/api/questions?ids=", "Questions.InvalidId")]
    [InlineData("/api/questions?ids=a&ids=", "Questions.InvalidId")]
    [InlineData("/api/questions?ids=a&lang=de", "Language.Unsupported")]
    [InlineData("/api/questions?lang=de", "Language.Unsupported")]
    public async Task Invalid_request_is_400_with_the_code_of_spec_5_7_without_touching_the_database(string url, string code)
    {
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = null });
        using var client = factory.CreateClient();

        var (status, body) = await GetAsync(client, url);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(["code", "message"], body.Select(pair => pair.Key));
        Assert.Equal(code, Str(body, "code"));
    }

    [Fact]
    public async Task Too_many_and_too_long_ids_are_400()
    {
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = null });
        using var client = factory.CreateClient();

        var tooMany = await GetAsync(client, "/api/questions?" + string.Join("&", Enumerable.Range(0, 101).Select(i => $"ids=q-{i}")));
        var tooLong = await GetAsync(client, $"/api/questions?ids=a&ids={new string('x', 101)}");

        Assert.Equal((HttpStatusCode.BadRequest, "Questions.TooMany"), (tooMany.Status, Str(tooMany.Body, "code")));
        Assert.Equal((HttpStatusCode.BadRequest, "Questions.InvalidId"), (tooLong.Status, Str(tooLong.Body, "code")));
    }

    [Fact]
    public async Task Hundred_ids_of_100_characters_pass_and_unknown_ones_give_an_empty_list()
    {
        var db = await postgres.CreateDatabaseAsync();
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db });
        using var client = factory.CreateClient();
        var url = "/api/questions?" + string.Join("&", Enumerable.Range(0, 100).Select(i => $"ids={i:000}{new string('x', 97)}"));

        var (status, body) = await GetAsync(client, url);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"questions":[]}""", body.ToJsonString());
    }

    [Fact]
    public async Task Thirty_first_request_within_a_minute_from_one_ip_is_429_and_does_not_spend_the_tests_limit()
    {
        // Rejected requests still spend permits, so no database is needed.
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = null });
        var first = IPAddress.Parse("203.0.113.1");
        var second = IPAddress.Parse("203.0.113.2");

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, first, HttpMethods.Get, "/api/questions"));
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, await SendFromAsync(factory.Server, first, HttpMethods.Get, "/api/questions"));
        Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, second, HttpMethods.Get, "/api/questions"));
        // POST /api/tests has its own partition: an empty body is a 400, not a 429.
        Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, first, HttpMethods.Post, "/api/tests"));
    }

    private async Task<string> TranslatedDatabaseAsync()
    {
        var root = Directory.CreateTempSubdirectory("prepround-questions-content-").FullName;
        try
        {
            TranslatedContent.WriteTo(root);
            var db = await postgres.CreateDatabaseAsync();
            await ImportAsync(db, root, includeDrafts: true);
            return db;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task ImportAsync(string db, string root, bool includeDrafts)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db })
            .Build();
        var services = new ServiceCollection();
        services.AddApplication().AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ImportContentCommand, ImportSummary>>();

        var result = await handler.Handle(new ImportContentCommand(root, IncludeDrafts: includeDrafts), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> GetAsync(HttpClient client, string url)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync(url, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return (response.StatusCode, JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<int> SendFromAsync(TestServer server, IPAddress address, string method, string path)
    {
        var context = await server.SendAsync(http =>
        {
            http.Request.Method = method;
            http.Request.Path = path;
            if (method == HttpMethods.Post)
            {
                http.Request.ContentType = "application/json";
                http.Request.Body = new MemoryStream("{}"u8.ToArray());
            }

            http.Connection.RemoteIpAddress = address;
        }, TestContext.Current.CancellationToken);
        return context.Response.StatusCode;
    }

    private static List<JsonObject> Questions(JsonObject body) =>
        body["questions"]!.AsArray().Select(question => question!.AsObject()).ToList();

    private static List<(int, string, bool)> Options(JsonObject question) =>
        question["options"]!.AsArray()
            .Select(option => (option!["key"]!.GetValue<int>(), Str(option.AsObject(), "text"), option["isCorrect"]!.GetValue<bool>()))
            .ToList();

    private static string Str(JsonObject node, string name) => node[name]!.GetValue<string>();
}
