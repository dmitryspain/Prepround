using Prepround.Application.Questions;
using Prepround.Domain.Catalog;
using Prepround.Domain.Shared;

namespace Prepround.Tests.Questions;

/// <summary>
/// The rules of <c>GET /api/questions</c> (spec 5.7) that live in the handler: order of the checks, the limits at their
/// edges, de-duplication and the language fallback, on a fake repository.
/// </summary>
public class GetQuestionsHandlerTests
{
    private static readonly DateTimeOffset Updated = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Limit_counts_duplicates_so_101_copies_of_one_id_are_too_many()
    {
        var repository = new FakeQuestionReadRepository(Question("q-1"));

        var result = await Handle(repository, Enumerable.Repeat("q-1", 101).ToArray());

        AssertError(result, QuestionErrors.TooManyCode);
        Assert.Empty(repository.Requests);
    }

    [Fact]
    public async Task Hundred_ids_with_duplicates_pass_and_the_repository_gets_each_id_once_in_first_appearance_order()
    {
        var repository = new FakeQuestionReadRepository(Question("q-2"), Question("q-1"));
        var ids = Enumerable.Range(0, 50).SelectMany(_ => new[] { "q-2", "q-1" }).ToArray();

        var result = await Handle(repository, ids);

        Assert.True(result.IsSuccess);
        Assert.Equal(["q-2", "q-1"], result.Value.Questions.Select(question => question.Id));
        Assert.Equal(["q-2", "q-1"], Assert.Single(repository.Requests));
    }

    [Fact]
    public async Task Too_many_is_checked_before_an_invalid_id_and_the_language_before_both()
    {
        var ids = Enumerable.Repeat("", 101).ToArray();

        AssertError(await Handle(new FakeQuestionReadRepository(), ids), QuestionErrors.TooManyCode);
        AssertError(await Handle(new FakeQuestionReadRepository(), ids, "de"), "Language.Unsupported");
        AssertError(await Handle(new FakeQuestionReadRepository(), (string?[]?)null, "de"), "Language.Unsupported");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Empty_or_too_long_id_is_invalid(int length)
    {
        var repository = new FakeQuestionReadRepository();

        AssertError(await Handle(repository, "ok", new string('x', length)), QuestionErrors.InvalidIdCode);
        AssertError(await Handle(repository, [null]), QuestionErrors.InvalidIdCode);
        Assert.Empty(repository.Requests);
    }

    [Fact]
    public async Task Id_of_exactly_100_characters_is_valid()
    {
        var id = new string('x', 100);

        var result = await Handle(new FakeQuestionReadRepository(Question(id)), id);

        Assert.Equal([id], result.Value.Questions.Select(question => question.Id));
    }

    [Fact]
    public async Task Missing_ids_are_skipped_and_an_empty_answer_needs_no_translation_lookup()
    {
        var repository = new FakeQuestionReadRepository();

        var result = await Handle(repository, ["nope"], "en");

        Assert.Empty(result.Value.Questions);
        Assert.Empty(repository.TranslationRequests);
    }

    [Fact]
    public async Task English_takes_texts_of_the_translation_and_keeps_answers_keys_code_sources_and_updated_at_of_the_question()
    {
        var repository = new FakeQuestionReadRepository(Question("q-1"), Question("q-2"))
        {
            Translations = [new QuestionTranslation("q-1", "en", "Text EN", ["A EN", "B EN", "C EN"], "Why EN")],
        };

        var result = await Handle(repository, ["q-1", "q-2"], "en");

        var (translated, untranslated) = (result.Value.Questions[0], result.Value.Questions[1]);
        Assert.Equal(("Text EN", "Why EN"), (translated.Text, translated.Explanation));
        Assert.Equal(
            [(0, "A EN", false), (1, "B EN", true), (2, "C EN", false)],
            translated.Options.Select(option => (option.Key, option.Text, option.IsCorrect)));
        Assert.Equal(("csharp", "var x = 1;"), (translated.Code!.Lang, translated.Code.Source));
        Assert.Equal(["https://example.org/q-1"], translated.Sources);
        Assert.Equal(Updated, translated.UpdatedAt);
        Assert.Equal(("multiple", "t", "lvl"), (translated.Type, translated.TopicId, translated.LevelId));
        Assert.Equal(("Текст q-2", "Пояснення q-2"), (untranslated.Text, untranslated.Explanation));
        Assert.Equal(["Варіант 0", "Варіант 1", "Варіант 2"], untranslated.Options.Select(option => option.Text));
    }

    [Fact]
    public async Task Base_language_never_asks_for_translations()
    {
        var repository = new FakeQuestionReadRepository(Question("q-1"));

        await Handle(repository, ["q-1"], "uk");
        await Handle(repository, ["q-1"]);

        Assert.Empty(repository.TranslationRequests);
    }

    private static Task<Result<QuestionsResponse>> Handle(FakeQuestionReadRepository repository, params string?[]? ids) =>
        Handle(repository, ids, null);

    private static Task<Result<QuestionsResponse>> Handle(
        FakeQuestionReadRepository repository, string?[]? ids, string? language) =>
        new GetQuestionsHandler(repository).Handle(new GetQuestionsQuery(ids, language), TestContext.Current.CancellationToken);

    private static void AssertError(Result<QuestionsResponse> result, string code)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(code, result.Error.Code);
    }

    private static Question Question(string id) => new(
        id, "f", "t", "lvl", QuestionType.Multiple, $"Текст {id}", "csharp", "var x = 1;",
        [new QuestionOption("Варіант 0", false), new QuestionOption("Варіант 1", true), new QuestionOption("Варіант 2", false)],
        $"Пояснення {id}", [$"https://example.org/{id}"], Updated);
}

/// <summary>Active questions in memory; records every call so a test can see what the handler asked for.</summary>
internal sealed class FakeQuestionReadRepository(params Question[] questions) : IQuestionReadRepository
{
    public List<IReadOnlyList<string>> Requests { get; } = [];

    public List<IReadOnlyList<string>> TranslationRequests { get; } = [];

    public IReadOnlyList<QuestionTranslation> Translations { get; init; } = [];

    public Task<IReadOnlyList<Question>> GetActiveQuestionsAsync(
        IReadOnlyCollection<string> questionIds, CancellationToken cancellationToken)
    {
        Requests.Add(questionIds.ToList());
        // Reversed on purpose: the repository promises no order, so the handler must restore it.
        return Task.FromResult<IReadOnlyList<Question>>(questions.Where(question => questionIds.Contains(question.Id)).Reverse().ToList());
    }

    public Task<IReadOnlyList<QuestionTranslation>> GetTranslationsAsync(
        IReadOnlyCollection<string> questionIds, string language, CancellationToken cancellationToken)
    {
        TranslationRequests.Add(questionIds.ToList());
        return Task.FromResult<IReadOnlyList<QuestionTranslation>>(
            Translations.Where(translation => translation.Language == language && questionIds.Contains(translation.QuestionId)).ToList());
    }
}
