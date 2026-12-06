using Prepround.Application.Accounts;

namespace Prepround.Infrastructure.Auth;

/// <summary>The same rule as <see cref="GoogleIdTokenVerifier"/>: an empty Client ID turns sign-in off.</summary>
public sealed class SignInAvailability : ISignInAvailability
{
    private readonly GoogleAuthSettings _settings;

    public SignInAvailability(GoogleAuthSettings settings)
    {
        _settings = settings;
    }

    public bool IsEnabled => !string.IsNullOrEmpty(_settings.ClientId);
}
