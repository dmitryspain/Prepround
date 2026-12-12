using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Prepround.Application;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Content.Import;
using Prepround.Infrastructure;
using Prepround.Tests.ContentTool;
using Prepround.Tests.Infrastructure;

namespace Prepround.Tests.Api;

/// <summary>
/// PRP-088: <c>GET /api/theory</c> and <c>GET /api/theory/{id}</c> (spec 5.10) through the real API on a
/// Testcontainers Postgres filled by the real import of a copy of the real content. In the files csharp-features
/// (order 2) comes before csharp-types (order 1), so the order of the list is the server's, not the files'.
/// </summary>
[Collection(PostgresCollection.Name)]
public class TheoryEndpointTests(PostgresFixture postgres)
{
    private const string FeaturesFile = "it/theory/csharp-features.yaml";

    private static readonly string[] SummaryKeys =
        ["id", "fieldId", "topicId", "order", "title", "summary", "levelIds", "readingMinutes", "updatedAt"];

    [Fact]
    public async Task List_is_in_spec_order_and_an_article_with_draft_en_is_only_in_ukrainian()
    {
        using var content = PublishedContent();
        content.Write(FeaturesFile, ImportCommandTests.WithoutEnglish(content.Read(FeaturesFile))
            .Replace("\nsections:\n", "\ndraft_en: true\nsections:\n", StringComparison.Ordinal));
        var db = await ImportedDatabaseAsync(content.Root);
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db });
        using var client = factory.CreateClient();

        var uk = await GetAsync(client, "/api/theory?lang=uk");
        var byDefault = await GetAsync(client, "/api/theory");
        var en = await GetAsync(client, "/api/theory?lang=en");

        Assert.Equal(HttpStatusCode.OK, uk.Status);
        Assert.Equal(["articles"], uk.Body.Select(pair => pair.Key));
        Assert.Equal(["csharp-types", "csharp-features", "dotnet-async"], Ids(uk.Body));
        Assert.Equal(uk.Body.ToJsonString(), byDefault.Body.ToJsonString());
        Assert.Equal(HttpStatusCode.OK, en.Status);
        Assert.Equal(["csharp-types", "dotnet-async"], Ids(en.Body));

        var first = Articles(uk.Body)[0];
        Assert.Equal(SummaryKeys, first.Select(pair => pair.Key));
        Assert.Equal(("it", "csharp", 1), (Str(first, "fieldId"), Str(first, "topicId"), first["order"]!.GetValue<int>()));
        Assert.Equal("""["junior","middle","senior"]""", first["levelIds"]!.ToJsonString());
        Assert.True(first["readingMinutes"]!.GetValue<int>() >= 1);
        Assert.Equal("C#: типи, nullability і generics", Str(first, "title"));
        Assert.Equal("C#: types, nullability and generics", Str(Articles(en.Body)[0], "title"));
        Assert.All(Articles(uk.Body), article =>
            Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?\+00:00$", Str(article, "updatedAt")));

        var featuresEn = await GetAsync(client, "/api/theory/csharp-features?lang=en");
        var featuresUk = await GetAsync(client, "/api/theory/csharp-features?lang=uk");

        Assert.Equal((HttpStatusCode.NotFound, "Theory.NotFound"), (featuresEn.Status, Str(featuresEn.Body, "code")));
        Assert.Equal((HttpStatusCode.OK, 2), (featuresUk.Status, featuresUk.Body["order"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Inactive_article_and_article_of_an_inactive_topic_are_left_out_and_give_404()
    {
        using var content = PublishedContent();
        var db = await ImportedDatabaseAsync(content.Root);
        // Rows stay: the import deactivates rather than deletes (ADR 010), so texts of both are still in the database.
        await ExecuteAsync(db, """UPDATE "TheoryArticles" SET "IsActive" = false WHERE "Id" = 'csharp-types'""");
        await ExecuteAsync(db, """UPDATE "Topics" SET "IsActive" = false WHERE "Id" = 'dotnet-async'""");
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db });
        using var client = factory.CreateClient();

        foreach (var language in new[] { "uk", "en" })
        {
            var list = await GetAsync(client, $"/api/theory?lang={language}");
            Assert.Equal(HttpStatusCode.OK, list.Status);
            Assert.Equal(["csharp-features"], Ids(list.Body));

            foreach (var id in new[] { "csharp-types", "dotnet-async", "nope" })
            {
                var (status, body) = await GetAsync(client, $"/api/theory/{id}?lang={language}");
                Assert.Equal(HttpStatusCode.NotFound, status);
                Assert.Equal(["code", "message"], body.Select(pair => pair.Key));
                Assert.Equal("Theory.NotFound", Str(body, "code"));
            }
        }
    }

    [Fact]
    public async Task Article_has_sections_in_file_order_and_each_block_carries_only_the_fields_of_its_type()
    {
        using var content = PublishedContent();
        var db = await ImportedDatabaseAsync(content.Root);
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db });
        using var client = factory.CreateClient();

        var (status, article) = await GetAsync(client, "/api/theory/dotnet-async?lang=en");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([.. SummaryKeys, "sections", "sources"], article.Select(pair => pair.Key));
        Assert.Equal("Async and multithreading in .NET", Str(article, "title"));
        Assert.EndsWith("+00:00", Str(article, "updatedAt"), StringComparison.Ordinal);
        var sections = article["sections"]!.AsArray().Select(section => section!.AsObject()).ToList();
        Assert.Equal("task-basics", Str(sections[0], "id"));
        Assert.Equal("Task and async/await", Str(sections[0], "title"));
        Assert.All(sections, section =>
            Assert.Equal(["id", "levelId", "title", "blocks", "interview"], section.Select(pair => pair.Key)));
        Assert.Equal(
            sections.Select(section => Str(section, "levelId")).Distinct(),
            article["levelIds"]!.AsArray().Select(level => level!.GetValue<string>()));
        Assert.NotEmpty(article["sources"]!.AsArray());

        var blocks = sections.SelectMany(section => section["blocks"]!.AsArray().Select(block => block!.AsObject())).ToList();
        Assert.Equal(
            ["callout", "code", "heading", "list", "paragraph"],
            blocks.Select(block => Str(block, "type")).Distinct().Order(StringComparer.Ordinal));
        Assert.All(blocks, block =>
        {
            var expected = Str(block, "type") switch
            {
                "code" => new[] { "type", "lang", "source" },
                "list" => ["type", "items"],
                "callout" => ["type", "kind", "text"],
                _ => ["type", "text"],
            };
            Assert.Equal(expected.Order(StringComparer.Ordinal), block.Select(pair => pair.Key).Order(StringComparer.Ordinal));
            Assert.All(block, pair => Assert.NotNull(pair.Value));
        });
        Assert.All(blocks.Where(block => Str(block, "type") == "callout"),
            block => Assert.Contains(Str(block, "kind"), new[] { "note", "warning" }));

        // code and sources do not depend on the language.
        var (_, ukArticle) = await GetAsync(client, "/api/theory/dotnet-async?lang=uk");
        Assert.Equal(article["sources"]!.ToJsonString(), ukArticle["sources"]!.ToJsonString());
        Assert.NotEqual(Str(article, "title"), Str(ukArticle, "title"));
    }

    [Theory]
    [InlineData("/api/theory?lang=de")]
    [InlineData("/api/theory/dotnet-async?lang=de")]
    [InlineData("/api/theory/nope?lang=de")]
    public async Task Unsupported_language_is_400_before_the_database(string url)
    {
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = null });
        using var client = factory.CreateClient();

        var (status, body) = await GetAsync(client, url);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(["code", "message"], body.Select(pair => pair.Key));
        Assert.Equal("Language.Unsupported", Str(body, "code"));
    }

    [Fact]
    public async Task Sixty_first_request_to_either_endpoint_within_a_minute_is_429_and_other_ips_and_policies_are_untouched()
    {
        // Rejected requests still spend permits, so no database is needed.
        await using var factory = ApiFactory.Create(settings: new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = null });
        var first = IPAddress.Parse("203.0.113.11");
        var second = IPAddress.Parse("203.0.113.12");

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, first, "/api/theory", "?lang=de"));
            Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, first, "/api/theory/x", "?lang=de"));
        }

        Assert.Equal(StatusCodes.Status429TooManyRequests, await SendFromAsync(factory.Server, first, "/api/theory/x", "?lang=de"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await SendFromAsync(factory.Server, first, "/api/theory", "?lang=de"));
        Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, second, "/api/theory", "?lang=de"));
        // GET /api/questions has its own partition.
        Assert.Equal(StatusCodes.Status400BadRequest, await SendFromAsync(factory.Server, first, "/api/questions", ""));
    }

    /// <summary>The three pilot articles of the real content (others removed, so new articles do not shift the
    /// expected lists), each published whatever the status of the real file.</summary>
    private static RealContentCopy PublishedContent()
    {
        string[] pilot = ["csharp-features.yaml", "csharp-types.yaml", "dotnet-async.yaml"];
        var content = new RealContentCopy();
        foreach (var file in Directory.GetFiles(Path.Combine(content.Root, "it", "theory"), "*.yaml"))
        {
            if (!pilot.Contains(Path.GetFileName(file)))
            {
                File.Delete(file);
                continue;
            }

            var relative = Path.GetRelativePath(content.Root, file);
            content.Write(relative, System.Text.RegularExpressions.Regex.Replace(
                content.Read(relative), @"^draft(_en)?: true\n", "", System.Text.RegularExpressions.RegexOptions.Multiline));
        }

        return content;
    }

    private async Task<string> ImportedDatabaseAsync(string root)
    {
        var db = await postgres.CreateDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db })
            .Build();
        var services = new ServiceCollection();
        services.AddApplication().AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ImportContentCommand, ImportSummary>>();

        var result = await handler.Handle(new ImportContentCommand(root, IncludeDrafts: false), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        return db;
    }

    private static async Task ExecuteAsync(string db, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(db);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(ct));
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> GetAsync(HttpClient client, string url)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync(url, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return (response.StatusCode, JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<int> SendFromAsync(TestServer server, IPAddress address, string path, string query)
    {
        var context = await server.SendAsync(http =>
        {
            http.Request.Method = HttpMethods.Get;
            http.Request.Path = path;
            http.Request.QueryString = new QueryString(query);
            http.Connection.RemoteIpAddress = address;
        }, TestContext.Current.CancellationToken);
        return context.Response.StatusCode;
    }

    private static List<JsonObject> Articles(JsonObject body) =>
        body["articles"]!.AsArray().Select(article => article!.AsObject()).ToList();

    private static List<string> Ids(JsonObject body) => Articles(body).Select(article => Str(article, "id")).ToList();

    private static string Str(JsonObject node, string name) => node[name]!.GetValue<string>();
}
