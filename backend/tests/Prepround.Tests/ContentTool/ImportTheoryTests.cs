using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prepround.Domain.Catalog;
using Prepround.Tests.Infrastructure;
using static Prepround.Tests.ContentTool.ContentToolProcess;

namespace Prepround.Tests.ContentTool;

/// <summary>
/// PRP-087 (ADR 010): <c>import</c> stores theory articles and their texts, through the real process against a
/// Testcontainers Postgres. The copy keeps one pilot article and makes sure it is published, so a default import takes it whatever the
/// status of the real file.
/// </summary>
public partial class ImportCommandTests
{
    private const string ArticleFile = "it/theory/csharp-types.yaml";
    private const string ArticleId = "csharp-types";

    /// <summary>A copy whose only theory article is <see cref="ArticleFile"/>, published (no <c>draft: true</c>).</summary>
    private static RealContentCopy WithOnePublishedArticle()
    {
        var content = new RealContentCopy();
        foreach (var file in Directory.GetFiles(Path.Combine(content.Root, "it", "theory"), "*.yaml"))
        {
            if (Path.GetFileName(file) != Path.GetFileName(ArticleFile))
            {
                File.Delete(file);
            }
        }

        // Published whether or not the real file is still a draft: the tests must not follow the pilot's status.
        content.Write(ArticleFile, Regex.Replace(content.Read(ArticleFile), @"^draft(_en)?: true\n", "", RegexOptions.Multiline));
        Assert.DoesNotMatch(new Regex("^draft", RegexOptions.Multiline), content.Read(ArticleFile));
        return content;
    }

    [Fact]
    public async Task Published_article_is_imported_with_a_text_per_language_and_a_repeat_changes_nothing()
    {
        var db = await postgres.CreateDatabaseAsync();
        using var content = WithOnePublishedArticle();

        var first = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(first.ExitCode == SuccessExitCode, first.Output);
        Assert.Equal("Статті теорії: додано 1, оновлено 0, деактивовано 0", first.StdoutLines[^2]);
        Assert.Equal("Тексти статей: додано 2, оновлено 0, видалено 0", first.StdoutLines[^1]);
        var afterFirst = await TheorySnapshotAsync(db);
        Assert.Equal(3, afterFirst.Count);

        // jsonb reorders keys and re-escapes text: the sections must still compare equal by value.
        var second = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(second.ExitCode == SuccessExitCode, second.Output);
        Assert.Equal(NothingChanged, second.StdoutLines);
        Assert.Equal(afterFirst, await TheorySnapshotAsync(db));
    }

    [Fact]
    public async Task Stored_blocks_keep_only_the_values_of_their_type_and_reading_time_is_set()
    {
        var db = await postgres.CreateDatabaseAsync();
        using var content = WithOnePublishedArticle();
        await ImportOkAsync(db, content.Root);

        var json = await ScalarAsync<string>(db,
            $"""SELECT "Sections"::text FROM "TheoryArticleContents" WHERE "ArticleId" = '{ArticleId}' AND "Language" = 'en'""");
        var blocks = JsonDocument.Parse(json).RootElement.EnumerateArray()
            .SelectMany(section => section.GetProperty("blocks").EnumerateArray())
            .ToList();
        string[] Keys(JsonElement block) => block.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();

        Assert.Contains(blocks, block => block.GetProperty("type").GetString() == "code");
        Assert.All(blocks, block =>
        {
            var expected = block.GetProperty("type").GetString() switch
            {
                "code" => new[] { "lang", "source", "type" },
                "list" => ["items", "type"],
                "callout" => ["kind", "text", "type"],
                _ => ["text", "type"],
            };
            Assert.Equal(expected, Keys(block));
        });
        Assert.True(await ScalarAsync<int>(db, $"""SELECT min("ReadingMinutes") FROM "TheoryArticleContents" WHERE "ArticleId" = '{ArticleId}'""") >= 1);
    }

    [Fact]
    public async Task Draft_en_removes_the_english_text_draft_deactivates_the_article_and_include_drafts_brings_it_back()
    {
        var db = await postgres.CreateDatabaseAsync();
        using var content = WithOnePublishedArticle();
        await ImportOkAsync(db, content.Root);

        // English gone from the file and held back, as rule 20 wants of an article without it.
        content.Write(ArticleFile, WithoutEnglish(content.Read(ArticleFile)).Replace("\nsections:\n", "\ndraft_en: true\nsections:\n"));
        var noEnglish = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(noEnglish.ExitCode == SuccessExitCode, noEnglish.Output);
        Assert.Equal(Summary(articles: (0, 1, 0), articleTexts: (0, 0, 1)), noEnglish.StdoutLines);
        Assert.Equal(["uk"], await LanguagesAsync(db));

        content.Write(ArticleFile, "draft: true\n" + content.Read(ArticleFile));
        var draft = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(draft.ExitCode == SuccessExitCode, draft.Output);
        Assert.Equal(Summary(articles: (0, 0, 1)), draft.StdoutLines);
        Assert.False(await ScalarAsync<bool>(db, $"""SELECT "IsActive" FROM "TheoryArticles" WHERE "Id" = '{ArticleId}'"""));
        var updatedAt = await ArticleUpdatedAtAsync(db);

        var withDrafts = await RunIsolatedAsync(db, null, "import", content.Root, IncludeDrafts);

        Assert.True(withDrafts.ExitCode == SuccessExitCode, withDrafts.Output);
        Assert.Equal(Summary(articles: (0, 1, 0)), withDrafts.StdoutLines);
        Assert.True(await ScalarAsync<bool>(db, $"""SELECT "IsActive" FROM "TheoryArticles" WHERE "Id" = '{ArticleId}'"""));
        // Reactivation alone is not a change of the content (ADR 010).
        Assert.Equal(updatedAt, await ArticleUpdatedAtAsync(db));
    }

    [Fact]
    public async Task Order_alone_keeps_UpdatedAt_and_an_english_paragraph_moves_it()
    {
        var db = await postgres.CreateDatabaseAsync();
        using var content = WithOnePublishedArticle();
        await ImportOkAsync(db, content.Root);
        var before = await ArticleUpdatedAtAsync(db);

        content.Replace(ArticleFile, "\norder: 1\n", "\norder: 2\n");
        var reordered = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(reordered.ExitCode == SuccessExitCode, reordered.Output);
        Assert.Equal(Summary(articles: (0, 1, 0)), reordered.StdoutLines);
        Assert.Equal(2, await ScalarAsync<int>(db, $"""SELECT "Order" FROM "TheoryArticles" WHERE "Id" = '{ArticleId}'"""));
        Assert.Equal(0L, await ScalarAsync<long>(db,
            $"""SELECT count(*) FROM "TheoryArticles" WHERE "UpdatedAt" > '{before:O}'::timestamptz"""));

        content.Replace(ArticleFile, "        text_en: \"", "        text_en: \"Changed. ");
        var paragraph = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(paragraph.ExitCode == SuccessExitCode, paragraph.Output);
        Assert.Equal(Summary(articles: (0, 1, 0), articleTexts: (0, 1, 0)), paragraph.StdoutLines);
        Assert.True(await ArticleUpdatedAtAsync(db) > before);
        Assert.Equal(1L, await ScalarAsync<long>(db,
            $"""SELECT count(*) FROM "TheoryArticleContents" WHERE "Sections"::text LIKE '%Changed. %'"""));
    }

    [Fact]
    public async Task Question_sources_and_article_sources_change_independently()
    {
        var db = await postgres.CreateDatabaseAsync();
        using var content = WithOnePublishedArticle();
        StartSql001WithSources(content, SourceB);
        await ImportOkAsync(db, content.Root);
        var theory = await TheorySnapshotAsync(db);
        var questionsUpdatedAt = await UpdatedAtByIdAsync(db);

        content.Replace(SqlFile, Sql001WithSources(SourceB), Sql001WithSources(SourceA, SourceB));
        var questionSources = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(questionSources.ExitCode == SuccessExitCode, questionSources.Output);
        Assert.Equal(Summary(questions: (0, 1, 0)), questionSources.StdoutLines);
        Assert.Equal(theory, await TheorySnapshotAsync(db));

        var questions = await PostgresFixture.SnapshotAsync(db);
        var articleUpdatedAt = await ArticleUpdatedAtAsync(db);
        // Swaps the first two links of the article: the page shows them in file order, so it is a change.
        var lines = content.Read(ArticleFile).Split('\n').ToList();
        var first = lines.IndexOf("sources:") + 1;
        (lines[first], lines[first + 1]) = (lines[first + 1], lines[first]);
        content.Write(ArticleFile, string.Join('\n', lines));
        var articleSources = await RunIsolatedAsync(db, null, "import", content.Root);

        Assert.True(articleSources.ExitCode == SuccessExitCode, articleSources.Output);
        Assert.Equal(Summary(articles: (0, 1, 0)), articleSources.StdoutLines);
        Assert.Equal(questions, await PostgresFixture.SnapshotAsync(db));
        Assert.Equal(questionsUpdatedAt, await UpdatedAtByIdAsync(db));
        Assert.True(await ArticleUpdatedAtAsync(db) > articleUpdatedAt);
    }

    /// <summary>
    /// Drops every <c>*_en</c> key of an article file with the lines of its value: deeper lines, and list items at the
    /// key's own indent (interview_en, items_en).
    /// </summary>
    internal static string WithoutEnglish(string yaml)
    {
        var output = new List<string>();
        int? dropping = null;
        foreach (var line in yaml.Split('\n'))
        {
            var indent = line.Length - line.TrimStart(' ').Length;
            if (dropping is { } column && line.Trim().Length > 0
                && (indent > column || (indent == column && line.AsSpan(indent).StartsWith("- "))))
            {
                continue;
            }

            dropping = null;
            var key = line.TrimStart(' ');
            var colon = key.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && !key.StartsWith("- ", StringComparison.Ordinal) && key[..colon].EndsWith("_en", StringComparison.Ordinal))
            {
                dropping = indent;
                continue;
            }

            output.Add(line);
        }

        var result = string.Join('\n', output);
        Assert.DoesNotContain("_en:", result);
        return result;
    }

    private static async Task<IReadOnlyList<string>> TheorySnapshotAsync(string db)
    {
        var ct = TestContext.Current.CancellationToken;
        var rows = new List<string>();
        await using var connection = new NpgsqlConnection(db);
        await connection.OpenAsync(ct);
        foreach (var table in new[] { "TheoryArticles", "TheoryArticleContents" })
        {
            await using var command = new NpgsqlCommand(
                $"SELECT '{table} ' || row_to_json(t)::text FROM \"{table}\" t ORDER BY row_to_json(t)::text", connection);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(reader.GetString(0));
            }
        }

        return rows;
    }

    private static async Task<DateTimeOffset> ArticleUpdatedAtAsync(string db)
    {
        await using var context = PostgresFixture.CreateContext(db);
        return (await context.TheoryArticles.AsNoTracking()
            .SingleAsync(article => article.Id == ArticleId, TestContext.Current.CancellationToken)).UpdatedAt;
    }

    private static async Task<List<string>> LanguagesAsync(string db)
    {
        await using var context = PostgresFixture.CreateContext(db);
        return await context.TheoryArticleContents.AsNoTracking()
            .Where(text => text.ArticleId == ArticleId)
            .Select(text => text.Language)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<T> ScalarAsync<T>(string db, string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(db);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }
}
