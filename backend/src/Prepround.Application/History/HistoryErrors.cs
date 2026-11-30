using Prepround.Domain.Shared;

namespace Prepround.Application.History;

/// <summary>
/// Errors of the account history (ADR 007, sections 5 and 6). An upload with any of them saves nothing of the whole batch.
/// </summary>
public static class HistoryErrors
{
    public const string BatchOutOfRangeCode = "Results.BatchOutOfRange";
    public const string InvalidIdCode = "Results.InvalidId";
    public const string DuplicateIdCode = "Results.DuplicateId";
    public const string InvalidFinishedAtCode = "Results.InvalidFinishedAt";
    public const string ElapsedOutOfRangeCode = "Results.ElapsedOutOfRange";
    public const string InvalidSetupCode = "Results.InvalidSetup";
    public const string FieldNotFoundCode = "Results.FieldNotFound";
    public const string QuestionCountOutOfRangeCode = "Results.QuestionCountOutOfRange";
    public const string DuplicateQuestionCode = "Results.DuplicateQuestion";
    public const string QuestionNotFoundCode = "Results.QuestionNotFound";
    public const string InvalidSelectedKeysCode = "Results.InvalidSelectedKeys";
    public const string NotFoundCode = "Results.NotFound";
    public const string SeenRequiredCode = "Seen.QuestionIdsRequired";
    public const string SeenInvalidIdCode = "Seen.InvalidId";
    public const string SeenTooManyCode = "Seen.TooMany";

    public static Error BatchOutOfRange(int count, int max) =>
        new(BatchOutOfRangeCode, $"За раз можна зберегти від 1 до {max} результатів, а надіслано {count}.");

    public static Error InvalidId(int index) =>
        new(InvalidIdCode, $"Результат №{index + 1}: потрібен додатний id.");

    public static Error DuplicateId(long id) =>
        new(DuplicateIdCode, $"Результат з id {id} надіслано більше одного разу.");

    public static Error InvalidFinishedAt(long id, TimeSpan tolerance) =>
        new(InvalidFinishedAtCode,
            $"Результат {id}: finishedAt потрібен і не може бути пізніше ніж за {tolerance.TotalMinutes:0} хв від часу сервера.");

    public static Error ElapsedOutOfRange(long id, long maxMs) =>
        new(ElapsedOutOfRangeCode, $"Результат {id}: elapsedMs має бути від 0 до {maxMs}.");

    public static Error InvalidSetup(long id, string reason) =>
        new(InvalidSetupCode, $"Результат {id}: некоректні налаштування тесту ({reason}).");

    public static Error FieldNotFound(long id, string fieldId) =>
        new(FieldNotFoundCode, $"Результат {id}: галузі «{fieldId}» немає.");

    public static Error QuestionCountOutOfRange(long id, int count, int min, int max) =>
        new(QuestionCountOutOfRangeCode, $"Результат {id}: питань має бути від {min} до {max}, а надіслано {count}.");

    public static Error DuplicateQuestion(long id, string questionId) =>
        new(DuplicateQuestionCode, $"Результат {id}: питання «{questionId}» трапляється більше одного разу.");

    public static Error QuestionNotFound(long id, string? questionId) =>
        new(QuestionNotFoundCode, $"Результат {id}: питання «{questionId}» немає.");

    public static Error InvalidSelectedKeys(long id, string questionId) =>
        new(InvalidSelectedKeysCode,
            $"Результат {id}, питання «{questionId}»: selectedKeys мають бути різними номерами наявних варіантів.");

    public static Error NotFound(long id) =>
        new(NotFoundCode, $"Результату {id} немає.");

    public static readonly Error SeenRequired = new(SeenRequiredCode, "Потрібен список questionIds.");

    public static Error SeenInvalidId(int index, int maxLength) =>
        new(SeenInvalidIdCode, $"questionIds[{index}]: id має бути непорожнім рядком до {maxLength} символів.");

    public static Error SeenTooManyInRequest(int count, int max) =>
        new(SeenTooManyCode, $"Забагато id за раз: {count}, а можна не більше {max}.");

    public static Error SeenTooManyForUser(int max) =>
        new(SeenTooManyCode, $"В акаунті може бути не більше {max} переглянутих питань.");
}
