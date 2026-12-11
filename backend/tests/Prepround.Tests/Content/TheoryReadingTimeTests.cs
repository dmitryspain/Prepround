using Prepround.Application.Content;
using Prepround.Domain.Catalog;

namespace Prepround.Tests.Content;

/// <summary>PRP-087 (ADR 010): words ÷ 200, rounded up, at least one minute; code is not read.</summary>
public class TheoryReadingTimeTests
{
    private static string Words(int count) => string.Join(' ', Enumerable.Repeat("слово", count));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(200, 1)]
    [InlineData(201, 2)]
    [InlineData(399, 2)]
    [InlineData(400, 2)]
    [InlineData(401, 3)]
    public void Minutes_are_words_over_200_rounded_up_and_at_least_one(int words, int minutes) =>
        Assert.Equal(minutes, TheoryReadingTime.Minutes("", "", [Section(new TheoryBlock("paragraph", Text: Words(words)))]));

    [Fact]
    public void Code_is_not_counted_so_an_article_of_only_code_reads_in_one_minute()
    {
        var code = new TheoryBlock("code", Lang: "csharp", Source: Words(1000));

        Assert.Equal(1, TheoryReadingTime.Minutes("", "", [Section(code)]));
    }

    [Fact]
    public void Title_summary_section_titles_list_items_callouts_and_interview_all_count()
    {
        // 1 + 2 + 1 + 3 + 2 + 2 = 11 words outside the paragraph; 390 more make 401.
        var section = new TheorySection("s", "level", "Розділ",
            [
                new TheoryBlock("list", Items: ["один два", "три"]),
                new TheoryBlock("callout", Text: "увага тут", Kind: "warning"),
                new TheoryBlock("paragraph", Text: Words(390)),
            ],
            ["питання раз?"]);

        Assert.Equal(3, TheoryReadingTime.Minutes("Заголовок", "Короткий   опис", [section]));
        Assert.Equal(2, TheoryReadingTime.Minutes("Заголовок", "Короткий", [section]));
    }

    private static TheorySection Section(TheoryBlock block) => new("s", "level", "", [block], []);
}
