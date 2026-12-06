using System.Globalization;
using Prepround.Application.Suggestions;
using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Tests.Mail;

/// <summary>PRP-076: letters per status and language, and the grapheme-safe excerpt.</summary>
public class SuggestionMailComposerTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, string> StatusesAndLanguages() => new()
    {
        { SuggestionStatuses.Approved, "uk" },
        { SuggestionStatuses.Approved, "en" },
        { SuggestionStatuses.Rejected, "uk" },
        { SuggestionStatuses.Rejected, "en" },
        { SuggestionStatuses.Published, "uk" },
        { SuggestionStatuses.Published, "en" },
    };

    [Theory]
    [MemberData(nameof(StatusesAndLanguages))]
    public async Task Letter_has_non_empty_subject_and_text_with_the_excerpt(string status, string language)
    {
        var letter = await Compose(Suggestion(status, language, "Що поверне запит SELECT 1?"));

        Assert.False(string.IsNullOrWhiteSpace(letter.Subject));
        Assert.False(string.IsNullOrWhiteSpace(letter.Text));
        Assert.Equal("person@example.com", letter.To);
        Assert.Contains("Що поверне запит SELECT 1?", letter.Text);
        Assert.DoesNotContain("<", letter.Subject + letter.Text);
        Assert.DoesNotContain("{", letter.Subject + letter.Text);
    }

    [Fact]
    public async Task All_six_subjects_and_texts_are_distinct()
    {
        var letters = new List<(string Subject, string Text)>();
        foreach (var status in new[] { SuggestionStatuses.Approved, SuggestionStatuses.Rejected, SuggestionStatuses.Published })
        foreach (var language in new[] { "uk", "en" })
        {
            var letter = await Compose(Suggestion(status, language, "Питання?"));
            letters.Add((letter.Subject, letter.Text));
        }

        Assert.Equal(6, letters.Select(l => l.Subject).Distinct().Count());
        Assert.Equal(6, letters.Select(l => l.Text).Distinct().Count());
    }

    [Fact]
    public async Task English_letter_is_english_and_ukrainian_letter_is_ukrainian()
    {
        var en = await Compose(Suggestion(SuggestionStatuses.Approved, "en", "Q?"));
        var uk = await Compose(Suggestion(SuggestionStatuses.Approved, "uk", "Q?"));

        Assert.DoesNotMatch("[А-Яа-яІіЇїЄєҐґ]", en.Subject + en.Text);
        Assert.Matches("[А-Яа-яІіЇїЄєҐґ]", uk.Subject);
    }

    [Theory]
    [InlineData("uk", "схоже питання вже є в тестах", "Коментар модератора: Вже є sql-012.")]
    [InlineData("en", "a similar question is already in the tests", "Moderator's note: Вже є sql-012.")]
    public async Task Rejected_letter_has_localized_reason_and_the_note(string language, string reason, string note)
    {
        var letter = await Compose(Suggestion(SuggestionStatuses.Rejected, language, "Q?", RejectReasons.Duplicate, "Вже є sql-012."));

        Assert.Contains(reason, letter.Text);
        Assert.Contains(note, letter.Text);
        Assert.DoesNotContain(RejectReasons.Duplicate + ".", letter.Text);
    }

    [Fact]
    public async Task Rejected_letter_without_note_has_no_note_line()
    {
        var letter = await Compose(Suggestion(SuggestionStatuses.Rejected, "uk", "Q?", RejectReasons.Unclear, null));

        Assert.DoesNotContain("Коментар модератора", letter.Text);
    }

    [Fact]
    public async Task Published_letter_has_the_topic_title_in_the_suggestion_language_and_the_site()
    {
        var repository = new TitleRepository(("sql", "en", "Databases"));
        var letter = await Compose(Suggestion(SuggestionStatuses.Published, "en", "Q?"), repository);

        Assert.Contains("\"Databases\"", letter.Text);
        Assert.Contains("https://prepround.space", letter.Text);
        Assert.Equal(("sql", "en"), Assert.Single(repository.Calls));
    }

    [Fact]
    public async Task Published_letter_falls_back_to_topic_id_when_topic_is_gone()
    {
        var letter = await Compose(Suggestion(SuggestionStatuses.Published, "uk", "Q?"), new TitleRepository());

        Assert.Contains("«sql»", letter.Text);
    }

    [Fact]
    public void Excerpt_of_600_characters_is_at_most_121_graphemes_and_ends_with_ellipsis()
    {
        var excerpt = SuggestionMailComposer.Excerpt(new string('a', 600));

        Assert.True(new StringInfo(excerpt).LengthInTextElements <= 121);
        Assert.EndsWith("…", excerpt);
        Assert.Equal(new string('a', 120) + "…", excerpt);
    }

    [Fact]
    public void Excerpt_of_exactly_120_graphemes_is_untouched_and_121_is_cut()
    {
        Assert.Equal(new string('b', 120), SuggestionMailComposer.Excerpt(new string('b', 120)));
        Assert.Equal(new string('b', 120) + "…", SuggestionMailComposer.Excerpt(new string('b', 121)));
    }

    [Theory]
    [InlineData("👨‍👩‍👧‍👦")] // ZWJ family: 7 UTF-16 units
    [InlineData("🇺🇦")] // flag: two regional indicators
    [InlineData("e\u0301")] // e + combining acute
    public void Excerpt_never_splits_a_grapheme_at_the_boundary(string grapheme)
    {
        // The 120th and 121st graphemes are the multi-unit ones, so a cut by chars would land inside them.
        var text = new string('x', 119) + string.Concat(Enumerable.Repeat(grapheme, 10));

        var excerpt = SuggestionMailComposer.Excerpt(text);

        Assert.Equal(new string('x', 119) + grapheme + "…", excerpt);
        Assert.Equal(121, new StringInfo(excerpt).LengthInTextElements);
    }

    [Fact]
    public void Excerpt_folds_line_breaks_into_one_line()
    {
        Assert.Equal("a b c", SuggestionMailComposer.Excerpt("a\n\n b\t c "));
    }

    private static Task<Prepround.Application.Abstractions.EmailMessage> Compose(
        QuestionSuggestion suggestion, TitleRepository? repository = null) =>
        new SuggestionMailComposer(repository ?? new TitleRepository(("sql", "uk", "Бази даних"), ("sql", "en", "Databases")))
            .ComposeAsync(suggestion, "person@example.com", TestContext.Current.CancellationToken);

    private static QuestionSuggestion Suggestion(
        string status, string language, string text, string reason = RejectReasons.Incorrect, string? note = "Нотатка.")
    {
        var suggestion = new QuestionSuggestion(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "sql",
            "level-b",
            language,
            new SuggestionPayload(text, null, [new("1", true), new("2", false)], null, null),
            "person@example.com",
            At);
        var result = status switch
        {
            SuggestionStatuses.Approved => suggestion.Approve(At),
            SuggestionStatuses.Rejected => suggestion.Reject(reason, note, At),
            SuggestionStatuses.Published => suggestion.Approve(At) is { IsSuccess: true } ? suggestion.Publish("sql-999", At) : Result.Failure(new Error("x", "x")),
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };
        Assert.True(result.IsSuccess);
        return suggestion;
    }
}

/// <summary>Only the topic title lookup is used by the composer; everything else is unreachable.</summary>
internal sealed class TitleRepository(params (string TopicId, string Language, string Title)[] titles) : ISuggestionRepository
{
    public List<(string TopicId, string Language)> Calls { get; } = [];

    public Task<string?> GetTopicTitleAsync(string topicId, string language, CancellationToken cancellationToken)
    {
        Calls.Add((topicId, language));
        return Task.FromResult(titles.Where(t => t.TopicId == topicId && t.Language == language).Select(t => (string?)t.Title).FirstOrDefault());
    }

    public Task<IReadOnlyList<string>> GetActiveTopicFieldIdsAsync(string topicId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> IsActiveLevelAsync(IReadOnlyCollection<string> fieldIds, string levelId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> HasGoogleIdentityAsync(Guid userId, string subject, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<int> CountPendingAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<int> CountPendingAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> TryAddAsync(QuestionSuggestion suggestion, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<QuestionSuggestion>> GetByUserAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<QuestionSuggestion?> FindAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<QuestionSuggestion>> ListByStatusAsync(string status, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> IsActiveQuestionAsync(string questionId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Result<QuestionSuggestion>> UpdateAsync(Guid id, Func<QuestionSuggestion, Result> change, CancellationToken cancellationToken) => throw new NotSupportedException();
}
