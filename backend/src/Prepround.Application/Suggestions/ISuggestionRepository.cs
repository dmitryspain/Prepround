using Prepround.Domain.Shared;
using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>Suggestions and the catalog checks they need. The implementation lives in Infrastructure, so Application stays free of EF Core.</summary>
public interface ISuggestionRepository
{
    /// <summary>Fields that have an active topic with this id; empty when none does.</summary>
    Task<IReadOnlyList<string>> GetActiveTopicFieldIdsAsync(string topicId, CancellationToken cancellationToken);

    /// <summary>
    /// The topic's title in <paramref name="language"/>, falling back to the base title (spec 5.1); an active topic
    /// wins over a deactivated one. Null when no topic has this id.
    /// </summary>
    Task<string?> GetTopicTitleAsync(string topicId, string language, CancellationToken cancellationToken);

    /// <summary>Whether the scale of one of the fields has an active level with this id.</summary>
    Task<bool> IsActiveLevelAsync(
        IReadOnlyCollection<string> fieldIds, string levelId, CancellationToken cancellationToken);

    /// <summary>Whether the user signs in with this Google <c>sub</c>.</summary>
    Task<bool> HasGoogleIdentityAsync(Guid userId, string subject, CancellationToken cancellationToken);

    /// <summary>Pending suggestions of the user.</summary>
    Task<int> CountPendingAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Pending suggestions of everyone.</summary>
    Task<int> CountPendingAsync(CancellationToken cancellationToken);

    /// <returns>False when the user was deleted meanwhile; nothing is written then.</returns>
    Task<bool> TryAddAsync(QuestionSuggestion suggestion, CancellationToken cancellationToken);

    /// <summary>Every suggestion of the user, untracked, oldest first.</summary>
    Task<IReadOnlyList<QuestionSuggestion>> GetByUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Untracked; null when there is no such suggestion.</summary>
    Task<QuestionSuggestion?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Suggestions in the status, untracked, oldest first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<QuestionSuggestion>> ListByStatusAsync(
        string status, int limit, CancellationToken cancellationToken);

    /// <summary>Whether the catalog has an active question with this id.</summary>
    Task<bool> IsActiveQuestionAsync(string questionId, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <paramref name="change"/> to the suggestion with its row locked and saves it when the change succeeds,
    /// so two concurrent moderators never both pass the same transition.
    /// </summary>
    /// <returns>The saved suggestion (untracked); <see cref="SuggestionReviewErrors.NotFound"/> or the change's error.</returns>
    Task<Result<QuestionSuggestion>> UpdateAsync(
        Guid id, Func<QuestionSuggestion, Result> change, CancellationToken cancellationToken);
}
