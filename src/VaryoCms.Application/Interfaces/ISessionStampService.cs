namespace VaryoCms.Application.Interfaces;

// A short fingerprint of everything that must end existing sessions when it changes: password, role and
// active flag. It is stored in the auth cookie and re-checked while the session is used.
public interface ISessionStampService
{
    // Null when the account no longer exists or is inactive.
    Task<string?> GetUserStampAsync(int tenantId, int userId, CancellationToken ct = default);
    Task<string?> GetSystemAdminStampAsync(int adminId, CancellationToken ct = default);

    // Drops the short-lived cache entry so a change is visible to the current instance at once.
    void Invalidate(int? tenantId, int userId);
}
