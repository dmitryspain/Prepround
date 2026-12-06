using Microsoft.EntityFrameworkCore;
using Prepround.Application.Accounts;
using Prepround.Domain.Accounts;

namespace Prepround.Infrastructure.Auth;

/// <summary>Matches the user's Google identity against <see cref="AdminSettings.GoogleSubjects"/> in one query.</summary>
public sealed class AdminAccess : IAdminAccess
{
    private readonly AdminSettings _settings;
    private readonly PreproundContext _context;

    public AdminAccess(AdminSettings settings, PreproundContext context)
    {
        _settings = settings;
        _context = context;
    }

    public async Task<bool> IsAdminAsync(Guid userId, CancellationToken cancellationToken)
    {
        // No admins configured: no database call at all.
        if (_settings.GoogleSubjects.Count == 0)
        {
            return false;
        }

        var subjects = _settings.GoogleSubjects;
        return await _context.UserIdentities.AnyAsync(
            identity => identity.UserId == userId
                        && identity.Provider == IdentityProviders.Google
                        && subjects.Contains(identity.Subject),
            cancellationToken);
    }
}
