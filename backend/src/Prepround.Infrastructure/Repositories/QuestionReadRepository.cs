using Microsoft.EntityFrameworkCore;
using Prepround.Application.Questions;
using Prepround.Domain.Catalog;

namespace Prepround.Infrastructure.Repositories;

public sealed class QuestionReadRepository : IQuestionReadRepository
{
    private readonly PreproundContext _context;

    public QuestionReadRepository(PreproundContext context)
    {
        _context = context;
    }

    /// <summary>Untracked: nothing here is written back.</summary>
    public async Task<IReadOnlyList<Question>> GetActiveQuestionsAsync(
        IReadOnlyCollection<string> questionIds,
        CancellationToken cancellationToken)
    {
        var ids = questionIds.ToArray();

        return await _context.Questions.AsNoTracking()
            .Where(question => question.IsActive && ids.Contains(question.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<QuestionTranslation>> GetTranslationsAsync(
        IReadOnlyCollection<string> questionIds,
        string language,
        CancellationToken cancellationToken)
    {
        var ids = questionIds.ToArray();

        return await _context.QuestionTranslations.AsNoTracking()
            .Where(translation => translation.Language == language && ids.Contains(translation.QuestionId))
            .ToListAsync(cancellationToken);
    }
}
