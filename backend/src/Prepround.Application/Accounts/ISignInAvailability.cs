namespace Prepround.Application.Accounts;

/// <summary>
/// Whether Google sign-in is on (a Client ID is configured), asked without verifying a token: a suggestion answers
/// 503 before checking its body (spec 5.8), while the verifier's network call comes only after that.
/// </summary>
public interface ISignInAvailability
{
    bool IsEnabled { get; }
}
