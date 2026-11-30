namespace Prepround.Application.Accounts;

/// <summary>The randomness seam of sessions: tests register a factory with known tokens.</summary>
public interface ISessionTokenFactory
{
    /// <summary>A new opaque token, safe to put in an Authorization header.</summary>
    string Create();
}
