namespace VaryoCms.Domain.Interfaces.Repositories;

// Tenant id is passed explicitly: this runs while the auth cookie is being validated, before the
// request's tenant context is final (impersonation is applied later).
public interface ISessionStampRepository
{
    // Password hash + role of an active, non-deleted account; null otherwise.
    Task<string?> GetUserSourceAsync(int tenantId, int userId, CancellationToken ct = default);
    Task<string?> GetSystemAdminSourceAsync(int adminId, CancellationToken ct = default);
}
