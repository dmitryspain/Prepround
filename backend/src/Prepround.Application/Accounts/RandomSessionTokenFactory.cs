using System.Buffers.Text;
using System.Security.Cryptography;

namespace Prepround.Application.Accounts;

/// <summary>32 bytes from the cryptographic generator, base64url without padding (ADR 007, section 2).</summary>
public sealed class RandomSessionTokenFactory : ISessionTokenFactory
{
    private const int TokenBytes = 32;

    public string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
}
