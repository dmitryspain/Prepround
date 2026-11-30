using Prepround.Domain.Shared;

namespace Prepround.Application.Accounts;

/// <summary>Errors of sign-in and sessions (ADR 007, section 2). None of them carries the credential or the token.</summary>
public static class AuthErrors
{
    public const string CredentialRequiredCode = "Auth.CredentialRequired";
    public const string InvalidCredentialCode = "Auth.InvalidCredential";
    public const string SignInDisabledCode = "Auth.SignInDisabled";
    public const string InvalidSessionCode = "Auth.InvalidSession";
    public const string AccountNotFoundCode = "Auth.AccountNotFound";

    public static readonly Error CredentialRequired = new(CredentialRequiredCode, "Потрібен credential від Google.");

    /// <summary>One error for every failed check, so the response does not tell an attacker which check failed.</summary>
    public static readonly Error InvalidCredential = new(InvalidCredentialCode, "Credential від Google недійсний.");

    /// <summary>No Client ID in the configuration: the API runs, only sign-in is off.</summary>
    public static readonly Error SignInDisabled = new(SignInDisabledCode, "Вхід через Google вимкнено: не задано Auth:Google:ClientId.");

    public static readonly Error InvalidSession = new(InvalidSessionCode, "Сесії немає або вона прострочена.");

    /// <summary>The account was deleted between authentication and the request (e.g. by another device).</summary>
    public static readonly Error AccountNotFound = new(AccountNotFoundCode, "Акаунта немає.");
}
