using Prepround.Tests.Content;
using static Prepround.Tests.ContentTool.ContentToolProcess;

namespace Prepround.Tests.ContentTool;

/// <summary>
/// <c>validate</c> over theory articles (ADR 010, rules 14–20) through the real process: a valid article is counted
/// in the summary, each broken copy exits with 1 and a "file: id: message" line naming the problem.
/// </summary>
public class ValidateTheoryTests
{
    private const string ArticleFile = "it/theory/alpha-sample.yaml";

    /// <summary>uk+en, two sections (junior, middle) and every block type, about topic alpha of the fixture.</summary>
    private const string ArticleYaml = """
        id: alpha-sample
        topic: alpha
        order: 1
        title: Вибірка
        title_en: Sample
        summary: Короткий опис статті.
        summary_en: A short summary.
        sections:
          - id: basics
            level: junior
            title: Основи
            title_en: Basics
            blocks:
              - type: heading
                text: Підзаголовок
                text_en: Subheading
              - type: paragraph
                text: "Текст із `кодом`."
                text_en: "Text with `code`."
              - type: code
                lang: csharp
                source: |
                  var x = 1;
              - type: list
                items: [Перший, Другий]
                items_en: [First, Second]
              - type: callout
                kind: warning
                text: Обережно.
                text_en: Careful.
            interview:
              - Що таке основи?
            interview_en:
              - What are the basics?
          - id: deeper
            level: middle
            title: Глибше
            title_en: Deeper
            blocks:
              - type: callout
                kind: note
                text: Примітка.
                text_en: Note.
            interview:
              - Чому так?
            interview_en:
              - Why so?
        sources:
          - https://learn.microsoft.com/en-us/dotnet/csharp/
        """;

    private const string DeeperSection = """
          - id: deeper
            level: middle
            title: Глибше
            title_en: Deeper
            blocks:
              - type: callout
                kind: note
                text: Примітка.
                text_en: Note.
            interview:
              - Чому так?
            interview_en:
              - Why so?

        """;

    private static readonly Dictionary<string, Action<ContentFixture>> Breakages = new()
    {
        // Rule 14.
        ["rule-14-file-name-differs-from-id"] = c => c.Move(ArticleFile, "it/theory/alpha-other.yaml"),
        ["rule-14-id-without-topic-prefix"] = c =>
        {
            c.Replace(ArticleFile, "id: alpha-sample", "id: sample");
            c.Move(ArticleFile, "it/theory/sample.yaml");
        },
        ["rule-14-id-in-two-fields"] = c =>
        {
            c.Write("med/field.yaml", "id: med\ntitle: Медицина\nlevels:\n  - id: junior\n    title: Junior\n");
            c.Write("med/topics/alpha.yaml", "id: alpha\ntitle: Alpha\ndraft_en: true\nquestions: []\n");
            c.Write("med/theory/alpha-sample.yaml", Article(c).Replace("level: middle", "level: junior", StringComparison.Ordinal));
        },
        // Rule 15.
        ["rule-15-unknown-topic"] = c => c.Replace(ArticleFile, "topic: alpha", "topic: gamma"),
        ["rule-15-repeated-order"] = c => c.Write("it/theory/alpha-second.yaml", Article(c).Replace("id: alpha-sample", "id: alpha-second", StringComparison.Ordinal)),
        ["rule-15-order-zero"] = c => c.Replace(ArticleFile, "order: 1", "order: 0"),
        ["rule-15-order-100"] = c => c.Replace(ArticleFile, "order: 1", "order: 100"),
        ["rule-15-order-not-integer"] = c => c.Replace(ArticleFile, "order: 1", "order: one"),
        ["rule-15-no-order"] = c => c.Replace(ArticleFile, "order: 1\n", ""),
        // Rule 16.
        ["rule-16-empty-summary"] = c => c.Replace(ArticleFile, "summary: Короткий опис статті.", "summary: \"\""),
        ["rule-16-summary-301"] = c => c.Replace(ArticleFile, "summary: Короткий опис статті.", $"summary: {new string('а', 301)}"),
        ["rule-16-no-title"] = c => c.Replace(ArticleFile, "title: Вибірка\n", ""),
        // Rule 17.
        ["rule-17-no-sections"] = c => c.Write(ArticleFile, ArticleWithSections(0)),
        ["rule-17-eleven-sections"] = c => c.Write(ArticleFile, ArticleWithSections(11)),
        ["rule-17-repeated-section-id"] = c => c.Replace(ArticleFile, "id: deeper", "id: basics"),
        ["rule-17-section-id-not-kebab"] = c => c.Replace(ArticleFile, "id: deeper", "id: Deeper"),
        ["rule-17-unknown-level"] = c => c.Replace(ArticleFile, "level: middle", "level: architect"),
        ["rule-17-junior-after-middle"] = c =>
        {
            c.Replace(ArticleFile, "level: junior", "level: senior");
            c.Replace(ArticleFile, "level: middle", "level: junior");
        },
        ["rule-17-no-blocks"] = c => c.Replace(ArticleFile, """
                blocks:
                  - type: callout
                    kind: note
                    text: Примітка.
                    text_en: Note.

            """, "    blocks: []\n"),
        ["rule-17-empty-interview"] = c =>
        {
            c.Replace(ArticleFile, "interview:\n      - Чому так?", "interview: []");
            c.Replace(ArticleFile, "interview_en:\n      - Why so?", "interview_en: []");
        },
        ["rule-17-six-interview"] = c =>
        {
            c.Replace(ArticleFile, "      - Чому так?", string.Join('\n', Enumerable.Range(1, 6).Select(i => $"      - Чому {i}?")));
            c.Replace(ArticleFile, "      - Why so?", string.Join('\n', Enumerable.Range(1, 6).Select(i => $"      - Why {i}?")));
        },
        ["rule-17-blank-interview-item"] = c => c.Replace(ArticleFile, "- Чому так?", "- \"  \""),
        // Rule 18.
        ["rule-18-unknown-type"] = c => c.Replace(ArticleFile, "type: callout\n        kind: note", "type: quote\n        kind: note"),
        ["rule-18-list-with-one-item"] = c =>
        {
            c.Replace(ArticleFile, "items: [Перший, Другий]", "items: [Перший]");
            c.Replace(ArticleFile, "items_en: [First, Second]", "items_en: [First]");
        },
        ["rule-18-list-with-13-items"] = c =>
        {
            c.Replace(ArticleFile, "items: [Перший, Другий]", $"items: [{string.Join(", ", Enumerable.Range(1, 13).Select(i => $"п{i}"))}]");
            c.Replace(ArticleFile, "items_en: [First, Second]", $"items_en: [{string.Join(", ", Enumerable.Range(1, 13).Select(i => $"i{i}"))}]");
        },
        ["rule-18-callout-tip"] = c => c.Replace(ArticleFile, "kind: note", "kind: tip"),
        ["rule-18-callout-without-kind"] = c => c.Replace(ArticleFile, "        kind: note\n", ""),
        ["rule-18-code-lang-not-kebab"] = c => c.Replace(ArticleFile, "lang: csharp", "lang: C#"),
        ["rule-18-empty-code"] = c => c.Replace(ArticleFile, "source: |\n          var x = 1;", "source: \"\""),
        ["rule-18-empty-paragraph"] = c => c.Replace(ArticleFile, "text: \"Текст із `кодом`.\"", "text: \"\""),
        ["rule-9-paragraph-with-source"] = c => c.Replace(ArticleFile, "text_en: \"Text with `code`.\"", "text_en: \"Text with `code`.\"\n        source: x"),
        ["rule-9-code-with-text"] = c => c.Replace(ArticleFile, "lang: csharp", "lang: csharp\n        text: x"),
        ["rule-9-title-de"] = c => c.Replace(ArticleFile, "title_en: Sample", "title_en: Sample\ntitle_de: Probe"),
        ["rule-9-unknown-article-key"] = c => c.Replace(ArticleFile, "order: 1", "order: 1\nlevel: junior"),
        // Rule 19.
        ["rule-19-no-sources"] = c => c.Replace(ArticleFile, "sources:\n  - https://learn.microsoft.com/en-us/dotnet/csharp/", ""),
        ["rule-19-http-source"] = c => c.Replace(ArticleFile, "  - https://learn", "  - http://learn"),
        ["rule-19-repeated-source"] = c => c.Replace(ArticleFile, "  - https://learn.microsoft.com/en-us/dotnet/csharp/",
            "  - https://learn.microsoft.com/en-us/dotnet/csharp/\n  - https://learn.microsoft.com/en-us/dotnet/csharp/"),
        // Rule 20.
        ["rule-20-items-en-of-another-length"] = c => c.Replace(ArticleFile, "items_en: [First, Second]", "items_en: [First, Second, Third]"),
        ["rule-20-interview-en-of-another-length"] = c => c.Replace(ArticleFile, "      - Why so?", "      - Why so?\n      - And why not?"),
        ["rule-20-partial-en"] = c => c.Replace(ArticleFile, "        text_en: \"Text with `code`.\"\n", ""),
        ["rule-20-blank-summary-en"] = c => c.Replace(ArticleFile, "summary_en: A short summary.", "summary_en: \"  \""),
        ["rule-20-published-without-en"] = c => c.Write(ArticleFile, WithoutEnglish(c.Read(ArticleFile))),
        ["rule-20-draft-en-false"] = c => c.Write(ArticleFile, "draft_en: false\n" + WithoutEnglish(c.Read(ArticleFile))),
        // Rule 14: only <field>/theory/*.yaml is read.
        ["rule-14-yml-extension"] = c => c.Write("it/theory/x.yml", ArticleYaml),
        ["rule-14-subfolder"] = c => c.Write("it/theory/sub/x.yaml", ArticleYaml),
    };

    [Fact]
    public async Task Valid_article_with_every_block_type_is_counted_in_the_summary()
    {
        using var content = WithArticle();

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == SuccessExitCode, run.Output);
        Assert.Empty(run.Stderr);
        Assert.Equal([$"{ContentFixture.Summary}, статей теорії 1"], run.StdoutLines);
    }

    [Fact]
    public async Task Draft_article_is_counted_among_the_drafts_and_may_lack_english()
    {
        using var content = WithArticle();
        content.Write(ArticleFile, "draft: true\n" + WithoutEnglish(ArticleYaml));

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == SuccessExitCode, run.Output);
        Assert.Equal([$"{ContentFixture.Summary}, статей теорії 1 (чернеток 1)"], run.StdoutLines);
    }

    [Fact]
    public async Task Article_without_english_is_valid_while_draft_en_holds_it_back()
    {
        using var content = WithArticle();
        content.Write(ArticleFile, "draft_en: true\n" + WithoutEnglish(ArticleYaml));

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == SuccessExitCode, run.Output);
        Assert.Equal([$"{ContentFixture.Summary}, статей теорії 1"], run.StdoutLines);
    }

    [Fact]
    public async Task Upper_bounds_of_rules_15_to_18_are_inclusive()
    {
        using var content = WithArticle();
        content.Write(ArticleFile, ArticleWithSections(10)
            .Replace("order: 1", "order: 99", StringComparison.Ordinal)
            .Replace("summary: Короткий опис статті.", $"summary: {new string('а', 300)}", StringComparison.Ordinal)
            .Replace("      - Чому так?", string.Join('\n', Enumerable.Range(1, 5).Select(i => $"      - Чому {i}?")), StringComparison.Ordinal)
            .Replace("      - Why so?", string.Join('\n', Enumerable.Range(1, 5).Select(i => $"      - Why {i}?")), StringComparison.Ordinal)
            .Replace("type: callout\n        kind: note\n        text: Примітка.\n        text_en: Note.",
                $"type: list\n        items: [{string.Join(", ", Enumerable.Range(1, 12).Select(i => $"п{i}"))}]\n" +
                $"        items_en: [{string.Join(", ", Enumerable.Range(1, 12).Select(i => $"i{i}"))}]",
                StringComparison.Ordinal));

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == SuccessExitCode, run.Output);
    }

    [Fact]
    public async Task Level_added_only_in_yaml_works_for_a_section()
    {
        using var content = WithArticle();
        content.Replace(ContentFixture.FieldFile, "    title: Senior", "    title: Senior\n  - id: architect\n    title: Architect");
        content.Replace(ArticleFile, "level: middle", "level: architect");

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == SuccessExitCode, run.Output);
    }

    [Fact]
    public async Task Sample_article_on_a_copy_of_the_real_content_is_valid_and_counted()
    {
        // The card's acceptance check: csharp-sample.yaml beside the real articles (pilot drafts of PRP-091).
        using var content = new RealContentCopy();
        var theory = Path.Combine(content.Root, "it", "theory");
        var before = Directory.Exists(theory) ? Directory.GetFiles(theory, "*.yaml").Length : 0;
        var drafts = Directory.Exists(theory)
            ? Directory.GetFiles(theory, "*.yaml").Count(path => File.ReadLines(path).Contains("draft: true"))
            : 0;
        Directory.CreateDirectory(theory);
        File.WriteAllText(Path.Combine(theory, "csharp-sample.yaml"), ArticleYaml
            .Replace("id: alpha-sample", "id: csharp-sample", StringComparison.Ordinal)
            .Replace("topic: alpha", "topic: csharp", StringComparison.Ordinal)
            .Replace("order: 1", "order: 99", StringComparison.Ordinal));

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == SuccessExitCode, run.Output);
        var line = Assert.Single(run.StdoutLines, output => output.StartsWith("it: ", StringComparison.Ordinal));
        Assert.EndsWith(
            $", статей теорії {before + 1}" + (drafts > 0 ? $" (чернеток {drafts})" : ""), line);
    }

    [Theory]
    [InlineData("rule-14-file-name-differs-from-id", "it/theory/alpha-other.yaml", "alpha-sample", "не збігається з id статті")]
    [InlineData("rule-14-id-without-topic-prefix", "it/theory/sample.yaml", "sample", "або починатися з «alpha-»")]
    [InlineData("rule-14-id-in-two-fields", "med/theory/alpha-sample.yaml", "alpha-sample", "уже використано в it/theory/alpha-sample.yaml")]
    [InlineData("rule-15-unknown-topic", ArticleFile, "alpha-sample", "Теми «gamma» немає")]
    [InlineData("rule-15-repeated-order", "it/theory/alpha-second.yaml", "alpha-second", "Порядок 1 у темі «alpha» уже має стаття «alpha-sample»")]
    [InlineData("rule-15-order-zero", ArticleFile, "alpha-sample", "(order) 0 поза межами")]
    [InlineData("rule-15-order-100", ArticleFile, "alpha-sample", "(order) 100 поза межами")]
    [InlineData("rule-15-order-not-integer", ArticleFile, "alpha-sample", "«order» у рядку 3 має бути цілим числом")]
    [InlineData("rule-15-no-order", ArticleFile, "alpha-sample", "Не вказано порядок статті")]
    [InlineData("rule-16-empty-summary", ArticleFile, "alpha-sample", "Порожній опис статті")]
    [InlineData("rule-16-summary-301", ArticleFile, "alpha-sample", "301 символів, допустимо до 300")]
    [InlineData("rule-16-no-title", ArticleFile, "alpha-sample", "Не вказано назву статті")]
    [InlineData("rule-17-no-sections", ArticleFile, "alpha-sample", "від 1 до 10, а їх 0")]
    [InlineData("rule-17-eleven-sections", ArticleFile, "alpha-sample", "від 1 до 10, а їх 11")]
    [InlineData("rule-17-repeated-section-id", ArticleFile, "alpha-sample#basics", "«basics» повторюється")]
    [InlineData("rule-17-section-id-not-kebab", ArticleFile, "alpha-sample#Deeper", "kebab-case")]
    [InlineData("rule-17-unknown-level", ArticleFile, "alpha-sample#deeper", "Рівня «architect» немає")]
    [InlineData("rule-17-junior-after-middle", ArticleFile, "alpha-sample#deeper", "рівня «junior» іде після розділу рівня «senior»")]
    [InlineData("rule-17-no-blocks", ArticleFile, "alpha-sample#deeper", "немає блоків")]
    [InlineData("rule-17-empty-interview", ArticleFile, "alpha-sample#deeper", "від 1 до 5, а їх 0")]
    [InlineData("rule-17-six-interview", ArticleFile, "alpha-sample#deeper", "від 1 до 5, а їх 6")]
    [InlineData("rule-17-blank-interview-item", ArticleFile, "alpha-sample#deeper", "у interview порожній")]
    [InlineData("rule-18-unknown-type", ArticleFile, "alpha-sample#deeper, блок №1", "Невідомий тип блоку «quote»")]
    [InlineData("rule-18-list-with-one-item", ArticleFile, "alpha-sample#basics, блок №4", "від 2 до 12, а їх 1")]
    [InlineData("rule-18-list-with-13-items", ArticleFile, "alpha-sample#basics, блок №4", "від 2 до 12, а їх 13")]
    [InlineData("rule-18-callout-tip", ArticleFile, "alpha-sample#deeper, блок №1", "Невідомий вид виноски «tip»")]
    [InlineData("rule-18-callout-without-kind", ArticleFile, "alpha-sample#deeper, блок №1", "Не вказано вид виноски")]
    [InlineData("rule-18-code-lang-not-kebab", ArticleFile, "alpha-sample#basics, блок №3", "«C#» має бути в kebab-case")]
    [InlineData("rule-18-empty-code", ArticleFile, "alpha-sample#basics, блок №3", "Порожній код")]
    [InlineData("rule-18-empty-paragraph", ArticleFile, "alpha-sample#basics, блок №2", "Порожній текст блоку paragraph")]
    [InlineData("rule-9-paragraph-with-source", ArticleFile, "alpha-sample#basics, блок №2", "Невідомий ключ «source» у рядку 20")]
    [InlineData("rule-9-code-with-text", ArticleFile, "alpha-sample#basics, блок №3", "Невідомий ключ «text» у рядку 22")]
    [InlineData("rule-9-title-de", ArticleFile, "alpha-sample", "«title_de»")]
    [InlineData("rule-9-unknown-article-key", ArticleFile, "alpha-sample", "«level»")]
    [InlineData("rule-19-no-sources", ArticleFile, "alpha-sample", "Немає джерел (sources)")]
    [InlineData("rule-19-http-source", ArticleFile, "alpha-sample", "«http://learn.microsoft.com/en-us/dotnet/csharp/» має бути абсолютним посиланням https")]
    [InlineData("rule-19-repeated-source", ArticleFile, "alpha-sample", "«https://learn.microsoft.com/en-us/dotnet/csharp/» повторюється")]
    [InlineData("rule-20-items-en-of-another-length", ArticleFile, "alpha-sample#basics, блок №4", "У items_en 3 пунктів, а в items 2")]
    [InlineData("rule-20-interview-en-of-another-length", ArticleFile, "alpha-sample#deeper", "У interview_en 2 пунктів, а в interview 1")]
    [InlineData("rule-20-partial-en", ArticleFile, "alpha-sample", "Неповний переклад мовою en: немає basics, блок №2: text_en")]
    [InlineData("rule-20-blank-summary-en", ArticleFile, "alpha-sample", "Порожнє значення summary_en")]
    [InlineData("rule-20-published-without-en", ArticleFile, "alpha-sample", "перекладу цією мовою немає")]
    [InlineData("rule-20-draft-en-false", ArticleFile, "alpha-sample", "перекладу цією мовою немає")]
    [InlineData("rule-14-yml-extension", "it/theory/x.yml", "", "не буде прочитано")]
    [InlineData("rule-14-subfolder", "it/theory/sub/x.yaml", "", "не буде прочитано")]
    public async Task Each_broken_article_exits_with_1_and_names_the_file_and_the_problem(
        string breakage, string file, string id, string fragment)
    {
        using var content = WithArticle();
        Breakages[breakage](content);

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == ContentErrorExitCode, run.Output);
        Assert.Empty(run.Stdout);
        var prefix = id.Length == 0 ? $"{file}: " : $"{file}: {id}: ";
        Assert.True(
            run.StderrLines.Any(line => line.StartsWith(prefix, StringComparison.Ordinal) && line.Contains(fragment, StringComparison.Ordinal)),
            $"No \"{prefix}…{fragment}…\" in:\n{run.Stderr}");
    }

    [Fact]
    public void Every_breakage_is_checked()
    {
        var checkedNames = typeof(ValidateTheoryTests)
            .GetMethod(nameof(Each_broken_article_exits_with_1_and_names_the_file_and_the_problem))!
            .GetCustomAttributes(typeof(InlineDataAttribute), false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        Assert.Equal(Breakages.Keys.Order(StringComparer.Ordinal), checkedNames.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Broken_article_does_not_hide_the_errors_of_a_topic_in_the_same_run()
    {
        // Validator errors on both sides: the article's rule 18 and the topic's rule 6, both reported.
        using var content = WithArticle();
        Breakages["rule-18-callout-tip"](content);
        content.Replace(ContentFixture.AlphaFile, "type: single", "type: singel");

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == ContentErrorExitCode, run.Output);
        Assert.Contains(run.StderrLines, line => line.StartsWith($"{ArticleFile}: alpha-sample#deeper, блок №1: ", StringComparison.Ordinal));
        Assert.Contains(run.StderrLines, line => line.StartsWith($"{ContentFixture.AlphaFile}: alpha-001: ", StringComparison.Ordinal) && line.Contains("singel", StringComparison.Ordinal));
        Assert.Equal("Помилок у контенті: 2.", run.StderrLines[^1]);
    }

    [Fact]
    public async Task Reader_error_in_an_article_keeps_topic_reader_errors_and_adds_no_false_missing_topic()
    {
        using var content = WithArticle();
        Breakages["rule-9-paragraph-with-source"](content);
        content.Replace(ContentFixture.AlphaFile, "correct: true", "corect: true");

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == ContentErrorExitCode, run.Output);
        Assert.Contains(run.StderrLines, line => line.StartsWith($"{ArticleFile}: ", StringComparison.Ordinal) && line.Contains("«source»", StringComparison.Ordinal));
        Assert.Contains(run.StderrLines, line => line.StartsWith($"{ContentFixture.AlphaFile}: alpha-001: ", StringComparison.Ordinal) && line.Contains("«corect»", StringComparison.Ordinal));
        Assert.DoesNotContain(run.StderrLines, line => line.Contains("немає в галузі", StringComparison.Ordinal));
        Assert.Equal("Помилок у контенті: 2.", run.StderrLines[^1]);
    }

    [Fact]
    public async Task Article_with_a_broken_field_yaml_still_reports_its_own_reader_errors()
    {
        using var content = WithArticle();
        Breakages["rule-9-unknown-article-key"](content);
        content.Replace(ContentFixture.FieldFile, "title: IT", "title: IT\ntitel: IT");

        var run = await RunAsync("validate", content.Root);

        Assert.True(run.ExitCode == ContentErrorExitCode, run.Output);
        Assert.Contains(run.StderrLines, line => line.StartsWith($"{ArticleFile}: alpha-sample: ", StringComparison.Ordinal));
        Assert.Contains(run.StderrLines, line => line.StartsWith($"{ContentFixture.FieldFile}: it: ", StringComparison.Ordinal));
    }

    private static ContentFixture WithArticle()
    {
        var content = new ContentFixture();
        content.Write(ArticleFile, ArticleYaml);
        return content;
    }

    private static string Article(ContentFixture content) => content.Read(ArticleFile);

    /// <summary>The article with <paramref name="count"/> sections, each a "deeper" one with its own id.</summary>
    private static string ArticleWithSections(int count)
    {
        var head = ArticleYaml[..ArticleYaml.IndexOf("sections:", StringComparison.Ordinal)];
        var tail = ArticleYaml[ArticleYaml.IndexOf("sources:", StringComparison.Ordinal)..];
        var sections = count == 0
            ? "sections: []\n"
            : "sections:\n" + string.Concat(Enumerable.Range(1, count)
                .Select(i => DeeperSection.Replace("id: deeper", $"id: deeper-{i}", StringComparison.Ordinal)));
        return head + sections + tail;
    }

    /// <summary>Drops every <c>*_en</c> line; the sample keeps each translation on one line or one list.</summary>
    private static string WithoutEnglish(string yaml)
    {
        var lines = yaml.Split('\n').ToList();
        var output = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("interview_en:", StringComparison.Ordinal))
            {
                var indent = lines[i].Length - trimmed.Length;
                while (i + 1 < lines.Count && lines[i + 1].Trim().Length > 0
                       && lines[i + 1].Length - lines[i + 1].TrimStart().Length > indent)
                {
                    i++;
                }

                continue;
            }

            if (trimmed.Split(':')[0].EndsWith("_en", StringComparison.Ordinal))
            {
                continue;
            }

            output.Add(lines[i]);
        }

        return string.Join('\n', output);
    }
}
