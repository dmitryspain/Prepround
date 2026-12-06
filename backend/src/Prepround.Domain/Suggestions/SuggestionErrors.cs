using Prepround.Domain.Shared;

namespace Prepround.Domain.Suggestions;

/// <summary>Errors of the suggestion state machine (ADR 009, section 6).</summary>
public static class SuggestionErrors
{
    public const string InvalidTransitionCode = "Suggestions.InvalidTransition";
    public const string InvalidReasonCode = "Suggestions.InvalidReason";
    public const string NothingToNotifyCode = "Suggestions.NothingToNotify";

    public static readonly Error InvalidTransition = new(InvalidTransitionCode, "Такий перехід статусу пропозиції заборонено.");

    public static readonly Error InvalidReason = new(InvalidReasonCode, "Невідома причина відхилення.");

    /// <summary>Nothing is owed: the letter for the current status was already sent or none is due.</summary>
    public static readonly Error NothingToNotify = new(NothingToNotifyCode, "Немає листа, який треба надіслати.");
}
