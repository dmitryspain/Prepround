using Prepround.Domain.Shared;

namespace Prepround.Application.Questions;

/// <summary>Validation errors of <c>GET /api/questions</c> (spec 5.7); every one is a 400 with its own code.</summary>
public static class QuestionErrors
{
    public const string IdsRequiredCode = "Questions.IdsRequired";
    public const string TooManyCode = "Questions.TooMany";
    public const string InvalidIdCode = "Questions.InvalidId";

    public static readonly Error IdsRequired = new(IdsRequiredCode, "Потрібен щонайменше один ids.");

    public static Error TooMany(int count, int max) =>
        new(TooManyCode, $"Забагато ids за раз: {count}, а можна не більше {max}.");

    public static Error InvalidId(int index, int maxLength) =>
        new(InvalidIdCode, $"ids[{index}]: id має бути непорожнім рядком до {maxLength} символів.");
}
