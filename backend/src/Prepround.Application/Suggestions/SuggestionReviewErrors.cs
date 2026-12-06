using Prepround.Domain.Shared;

namespace Prepround.Application.Suggestions;

/// <summary>
/// Errors of <c>/api/admin/suggestions</c> (spec 5.9) beyond the state-machine ones in
/// <see cref="Domain.Suggestions.SuggestionErrors"/>.
/// </summary>
public static class SuggestionReviewErrors
{
    public const string NotFoundCode = "Suggestions.NotFound";
    public const string InvalidStatusCode = "Suggestions.InvalidStatus";
    public const string InvalidNoteCode = "Suggestions.InvalidNote";
    public const string QuestionNotPublishedCode = "Suggestions.QuestionNotPublished";

    public static readonly Error NotFound = new(NotFoundCode, "Пропозиції з таким id немає.");

    public static readonly Error InvalidStatus = new(InvalidStatusCode, "Невідомий статус пропозиції.");

    public static readonly Error InvalidNote = new(
        InvalidNoteCode, $"Примітка має бути не довшою за {SuggestionLimits.MaxReviewNoteLength} символів.");

    /// <summary>The letter "published" goes only after the question reached the catalog (ADR 009, section 6).</summary>
    public static readonly Error QuestionNotPublished =
        new(QuestionNotPublishedCode, "Активного питання з таким id у каталозі немає: спершу імпортуйте його.");
}
