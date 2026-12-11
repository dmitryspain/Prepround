using Prepround.Domain.Catalog;

namespace Prepround.Application.Content;

/// <summary>Reading time of a theory article in one language (ADR 010), stored by the import.</summary>
public static class TheoryReadingTime
{
    public const int WordsPerMinute = 200;

    /// <summary>
    /// Words of the title, the summary, the section titles, every block but code and the interview questions,
    /// divided by <see cref="WordsPerMinute"/> and rounded up; at least one minute. A word is a run of non-whitespace.
    /// </summary>
    public static int Minutes(string title, string summary, IEnumerable<TheorySection> sections)
    {
        var words = CountWords(title) + CountWords(summary);
        foreach (var section in sections)
        {
            words += CountWords(section.Title) + section.Interview.Sum(CountWords);
            foreach (var block in section.Blocks)
            {
                // Code is read differently from prose, and its length would skew the estimate.
                if (block.Source is not null)
                {
                    continue;
                }

                words += CountWords(block.Text) + (block.Items?.Sum(CountWords) ?? 0);
            }
        }

        return Math.Max(1, (words + WordsPerMinute - 1) / WordsPerMinute);
    }

    private static int CountWords(string? text) =>
        string.IsNullOrEmpty(text)
            ? 0
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
}
