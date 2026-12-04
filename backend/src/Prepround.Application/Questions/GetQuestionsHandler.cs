using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Content;
using Prepround.Application.TestGeneration;
using Prepround.Domain.Catalog;
using Prepround.Domain.Shared;

namespace Prepround.Application.Questions;

/// <summary>
/// Questions by id for the review of a saved test (spec 5.7): validates the request in the order of the spec, then
/// returns the active ones. A question without a translation to <c>lang</c> comes in the base language, because a
/// history entry does not know the language of its test and a missing question is worse than a language (ADR 008).
/// </summary>
public sealed class GetQuestionsHandler : IQueryHandler<GetQuestionsQuery, QuestionsResponse>
{
    /// <summary>A test has at most 100 questions (spec 5.2).</summary>
    public const int MaxIdCount = 100;
    public const int MaxIdLength = 100;

    private readonly IQuestionReadRepository _repository;

    public GetQuestionsHandler(IQuestionReadRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<QuestionsResponse>> Handle(GetQuestionsQuery query, CancellationToken cancellationToken)
    {
        // First, as in spec 5.2.
        var language = RequestLanguage.Resolve(query.Language);
        if (language.IsFailure)
        {
            return Result.Failure<QuestionsResponse>(language.Error);
        }

        if (query.Ids is null || query.Ids.Count == 0)
        {
            return Result.Failure<QuestionsResponse>(QuestionErrors.IdsRequired);
        }

        // Counted as sent, duplicates included: the limit is on the request size, not on distinct ids.
        if (query.Ids.Count > MaxIdCount)
        {
            return Result.Failure<QuestionsResponse>(QuestionErrors.TooMany(query.Ids.Count, MaxIdCount));
        }

        // Insertion order of a list plus a set: each id once, in the order of its first appearance.
        var ids = new List<string>();
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < query.Ids.Count; index++)
        {
            if (query.Ids[index] is not { Length: > 0 and <= MaxIdLength } id)
            {
                return Result.Failure<QuestionsResponse>(QuestionErrors.InvalidId(index, MaxIdLength));
            }

            if (distinct.Add(id))
            {
                ids.Add(id);
            }
        }

        var questions = (await _repository.GetActiveQuestionsAsync(ids, cancellationToken))
            .ToDictionary(question => question.Id, StringComparer.Ordinal);
        var found = ids.Where(questions.ContainsKey).ToList();

        var translations = language.Value == ContentLanguages.Base || found.Count == 0
            ? new Dictionary<string, QuestionTranslation>(StringComparer.Ordinal)
            : (await _repository.GetTranslationsAsync(found, language.Value, cancellationToken))
                .ToDictionary(translation => translation.QuestionId, StringComparer.Ordinal);

        return new QuestionsResponse(
            found.Select(id => ToResponse(questions[id], translations.GetValueOrDefault(id))).ToList());
    }

    /// <param name="translation">
    /// Null in the base language and for a question without a translation. Only the texts come from it; which options
    /// are correct stays that of the question, so a translation cannot change the answer.
    /// </param>
    private static QuestionResponse ToResponse(Question question, QuestionTranslation? translation) => new(
        question.Id,
        question.TopicId,
        question.LevelId,
        // The same words as in the content files and in the database: single, multiple.
        question.Type.ToString().ToLowerInvariant(),
        translation?.Text ?? question.Text,
        question is { CodeLang: { } lang, CodeSource: { } source } ? new QuestionCodeResponse(lang, source) : null,
        question.Options
            .Select((option, key) => new TestOptionResponse(
                key,
                // Option texts of a translation are in file order, so the key indexes them as it does the options.
                translation?.OptionTexts[key] ?? option.Text,
                option.IsCorrect))
            .ToList(),
        translation?.Explanation ?? question.Explanation,
        question.Sources,
        question.UpdatedAt);
}
