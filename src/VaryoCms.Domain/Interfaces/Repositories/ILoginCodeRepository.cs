using VaryoCms.Domain.Entities;

namespace VaryoCms.Domain.Interfaces.Repositories;

public interface ILoginCodeRepository
{
    // Inserts a new code (replaces any existing unused code for the same email+tenant).
    Task UpsertAsync(string email, string tenantType, int? tenantId, string code, DateTime expiresAt, CancellationToken ct = default);

    // Returns the most recent unused, non-expired code for the given identity.
    Task<LoginCode?> GetActiveAsync(string email, string tenantType, int? tenantId, CancellationToken ct = default);

    // Atomically spends one attempt. False when the code is used, expired or out of attempts — so parallel
    // guesses can never exceed maxAttempts.
    Task<bool> TryConsumeAttemptAsync(long id, int maxAttempts, CancellationToken ct = default);

    // False when the code was already redeemed (a code signs in exactly once).
    Task<bool> MarkUsedAsync(long id, CancellationToken ct = default);

    // Deletes all unused codes for the identity (called on expiry/lock-out redirect).
    Task DeleteByEmailAsync(string email, string tenantType, int? tenantId, CancellationToken ct = default);
}
