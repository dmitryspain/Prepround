using Microsoft.AspNetCore.Authorization;
using Prepround.Application.Accounts;

namespace Prepround.Api.Authentication;

/// <summary>
/// The <c>Admin</c> policy of <c>/api/admin/*</c> (ADR 009, section 5): a valid <c>X-Admin-Key</c>, or a session of a
/// user whose Google <c>sub</c> is configured. Nobody → 401, a non-admin session → 403, both without a body.
/// </summary>
public static class AdminPolicy
{
    public const string Name = "Admin";

    public static AuthorizationOptions AddAdminPolicy(this AuthorizationOptions options)
    {
        options.AddPolicy(Name, policy => policy
            .AddAuthenticationSchemes(SessionAuthenticationHandler.SchemeName, AdminKeyAuthenticationHandler.SchemeName)
            .RequireAuthenticatedUser()
            .AddRequirements(new AdminRequirement()));
        return options;
    }
}

public sealed class AdminRequirement : IAuthorizationRequirement;

/// <summary>The key decides on its own; a session asks <see cref="IAdminAccess"/>, the same rule as <c>isAdmin</c>.</summary>
public sealed class AdminAuthorizationHandler : AuthorizationHandler<AdminRequirement>
{
    private readonly IAdminAccess _adminAccess;

    public AdminAuthorizationHandler(IAdminAccess adminAccess)
    {
        _adminAccess = adminAccess;
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminRequirement requirement)
    {
        if (context.User.HasClaim(claim => claim.Type == AdminKeyAuthenticationHandler.AdminKeyClaim))
        {
            context.Succeed(requirement);
            return;
        }

        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (context.User.FindUserId() is { } userId && await _adminAccess.IsAdminAsync(userId, cancellationToken))
        {
            context.Succeed(requirement);
        }
    }
}
