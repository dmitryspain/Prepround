namespace Prepround.Application.Accounts;

/// <summary>
/// Who moderates (ADR 009, section 5): users whose Google <c>sub</c> is in <c>Admin:GoogleSubjects</c>. Asked only
/// where the role matters (<c>GET /api/me</c>, <c>/api/admin/*</c>), so ordinary requests get no extra database call.
/// </summary>
public interface IAdminAccess
{
    /// <summary>False for everyone while the configured list is empty.</summary>
    Task<bool> IsAdminAsync(Guid userId, CancellationToken cancellationToken);
}
