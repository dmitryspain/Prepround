using Prepround.Domain.Catalog;

namespace Prepround.Application.Questions;

/// <summary>Read side of the questions by id. The implementation lives in Infrastructure, so Application stays free of EF Core.</summary>
public interface IQuestionReadRepository
{
    /// <summary>
    /// The active questions among <paramref name="questionIds"/>, untracked, in no particular order; unknown and
    /// deactivated ids are absent (ADR 008).
    /// </summary>
    Task<IReadOnlyList<Question>> GetActiveQuestionsAsync(
        IReadOnlyCollection<string> questionIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// Translations of the questions to a translation language, untracked, in no particular order; a question
    /// without one is absent.
    /// </summary>
    Task<IReadOnlyList<QuestionTranslation>> GetTranslationsAsync(
        IReadOnlyCollection<string> questionIds,
        string language,
        CancellationToken cancellationToken);
}
