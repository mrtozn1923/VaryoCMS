namespace VaryoCms.Domain.Interfaces.Repositories;

// Housekeeping over operational tables only. Audit logs and content are never touched here.
public interface IMaintenanceRepository
{
    // Both delete in small batches and return the number of rows removed.
    Task<int> DeleteLogsBeforeAsync(DateTime cutoffUtc, CancellationToken ct = default);
    Task<int> DeleteLoginCodesBeforeAsync(DateTime cutoffUtc, CancellationToken ct = default);
}
