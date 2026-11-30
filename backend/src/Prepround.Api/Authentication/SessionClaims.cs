using System.Security.Claims;

namespace Prepround.Api.Authentication;

/// <summary>Claims the <c>Session</c> scheme puts on the user, and typed access to them for controllers.</summary>
public static class SessionClaims
{
    public const string SessionId = "sid";

    /// <summary>The account id; only for requests that passed <c>[Authorize]</c>.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)
                   ?? throw new InvalidOperationException("The request is not authenticated by the Session scheme."));

    /// <summary>The account id when the request carried a valid session; null for an anonymous one.</summary>
    public static Guid? FindUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId ? Guid.Parse(userId) : null;

    /// <summary>The id of the session the request came with; only for requests that passed <c>[Authorize]</c>.</summary>
    public static Guid GetSessionId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(SessionId)
                   ?? throw new InvalidOperationException("The request is not authenticated by the Session scheme."));
}
