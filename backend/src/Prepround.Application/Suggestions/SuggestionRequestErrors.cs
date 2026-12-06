using Prepround.Domain.Shared;

namespace Prepround.Application.Suggestions;

/// <summary>
/// Errors of <c>POST /api/suggestions</c> (spec 5.8). Named apart from <see cref="Domain.Suggestions.SuggestionErrors"/>,
/// which holds the state-machine errors, so a handler can use both namespaces; the codes share the <c>Suggestions.</c> area.
/// </summary>
public static class SuggestionRequestErrors
{
    public const string CredentialRequiredCode = "Suggestions.CredentialRequired";
    public const string ConsentRequiredCode = "Suggestions.ConsentRequired";
    public const string InvalidLanguageCode = "Suggestions.InvalidLanguage";
    public const string TopicNotFoundCode = "Suggestions.TopicNotFound";
    public const string LevelNotFoundCode = "Suggestions.LevelNotFound";
    public const string InvalidTextCode = "Suggestions.InvalidText";
    public const string InvalidCodeCode = "Suggestions.InvalidCode";
    public const string InvalidOptionsCode = "Suggestions.InvalidOptions";
    public const string InvalidCorrectCountCode = "Suggestions.InvalidCorrectCount";
    public const string InvalidExplanationCode = "Suggestions.InvalidExplanation";
    public const string InvalidSourceUrlCode = "Suggestions.InvalidSourceUrl";
    public const string InvalidCredentialCode = "Suggestions.InvalidCredential";
    public const string IdentityMismatchCode = "Suggestions.IdentityMismatch";
    public const string EmailUnverifiedCode = "Suggestions.EmailUnverified";
    public const string TooManyPendingCode = "Suggestions.TooManyPending";
    public const string QueueFullCode = "Suggestions.QueueFull";

    public static readonly Error CredentialRequired =
        new(CredentialRequiredCode, "Потрібен свіжий credential від Google: з нього береться email для відповіді.");

    public static readonly Error ConsentRequired =
        new(ConsentRequiredCode, "Потрібна згода на зміну й публікацію питання (consent: true).");

    public static readonly Error InvalidLanguage = new(InvalidLanguageCode, "Невідома мова пропозиції.");

    public static readonly Error TopicNotFound = new(TopicNotFoundCode, "Активної теми з таким id немає.");

    public static readonly Error LevelNotFound = new(LevelNotFoundCode, "Такого рівня немає у шкалі галузі теми.");

    public static readonly Error InvalidText = new(
        InvalidTextCode,
        $"Умова має бути від {SuggestionLimits.MinTextLength} до {SuggestionLimits.MaxTextLength} символів.");

    public static readonly Error InvalidCode =
        new(InvalidCodeCode, $"Код має бути не довшим за {SuggestionLimits.MaxCodeLength} символів.");

    public static readonly Error InvalidOptions = new(
        InvalidOptionsCode,
        $"Потрібно рівно {SuggestionLimits.OptionCount} різні (без урахування регістру) варіанти від "
        + $"{SuggestionLimits.MinOptionLength} до {SuggestionLimits.MaxOptionLength} символів.");

    public static readonly Error InvalidCorrectCount = new(
        InvalidCorrectCountCode,
        $"Правильних варіантів має бути від {SuggestionLimits.MinCorrectCount} до {SuggestionLimits.MaxCorrectCount}.");

    public static readonly Error InvalidExplanation = new(
        InvalidExplanationCode, $"Пояснення має бути не довшим за {SuggestionLimits.MaxExplanationLength} символів.");

    public static readonly Error InvalidSourceUrl = new(
        InvalidSourceUrlCode,
        $"Джерело має бути абсолютним https-посиланням до {SuggestionLimits.MaxSourceUrlLength} символів.");

    /// <summary>One error for every failed check of the token, as at sign-in.</summary>
    public static readonly Error InvalidCredential = new(InvalidCredentialCode, "Credential від Google недійсний.");

    public static readonly Error IdentityMismatch =
        new(IdentityMismatchCode, "Credential належить іншому Google-акаунту, ніж сесія.");

    public static readonly Error EmailUnverified = new(EmailUnverifiedCode, "Google не підтвердив email цього акаунта.");

    public static Error TooManyPending(int max) =>
        new(TooManyPendingCode, $"На розгляді вже {max} ваших пропозицій; нові можна надіслати після модерації.");

    public static Error QueueFull(int max) =>
        new(QueueFullCode, $"Черга модерації повна ({max} пропозицій); спробуйте пізніше.");
}
