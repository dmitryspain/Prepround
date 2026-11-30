using System.Security.Cryptography;
using System.Text;

namespace Prepround.Application.Accounts;

/// <summary>How long sessions live and how many a user keeps (ADR 007, section 2).</summary>
public static class SessionPolicy
{
    /// <summary>A session expires this long after it was last used.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    /// <summary>Last use is written at most this often, so a busy session does not write on every request.</summary>
    public static readonly TimeSpan TouchInterval = TimeSpan.FromDays(1);

    /// <summary>A new sign-in drops the least recently used sessions beyond this number.</summary>
    public const int MaxPerUser = 10;

    /// <summary>
    /// SHA-256 of the token's UTF-8 text: only this is stored, so a leaked table gives no working tokens.
    /// A plain hash is enough because the token itself is 256 random bits, nothing to guess.
    /// </summary>
    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
