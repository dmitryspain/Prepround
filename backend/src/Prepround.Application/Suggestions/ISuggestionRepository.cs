using Prepround.Domain.Suggestions;

namespace Prepround.Application.Suggestions;

/// <summary>Suggestions and the catalog checks they need. The implementation lives in Infrastructure, so Application stays free of EF Core.</summary>
public interface ISuggestionRepository
{
    /// <summary>Fields that have an active topic with this id; empty when none does.</summary>
    Task<IReadOnlyList<string>> GetActiveTopicFieldIdsAsync(string topicId, CancellationToken cancellationToken);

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
}
