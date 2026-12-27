using Dapper;
using VaryoCms.Domain.Interfaces.Repositories;

namespace VaryoCms.Infrastructure.Persistence.Repositories;

public class MaintenanceRepository : BaseRepository, IMaintenanceRepository
{
    // Small batches keep locks short and the transaction log small.
    private const int BatchSize = 2000;

    public MaintenanceRepository(IDbConnectionFactory connectionFactory) : base(connectionFactory) { }

    public Task<int> DeleteLogsBeforeAsync(DateTime cutoffUtc, CancellationToken ct = default)
        => DeleteInBatchesAsync("DELETE TOP (@BatchSize) FROM logs WHERE time_stamp < @Cutoff", cutoffUtc, ct);

    public Task<int> DeleteLoginCodesBeforeAsync(DateTime cutoffUtc, CancellationToken ct = default)
        => DeleteInBatchesAsync("DELETE TOP (@BatchSize) FROM login_codes WHERE expires_at < @Cutoff", cutoffUtc, ct);

    private async Task<int> DeleteInBatchesAsync(string sql, DateTime cutoffUtc, CancellationToken ct)
    {
        using var conn = CreateConnection();
        int total = 0, affected;
        do
        {
            affected = await conn.ExecuteAsync(new CommandDefinition(
                sql, new { BatchSize, Cutoff = cutoffUtc }, cancellationToken: ct));
            total += affected;
        } while (affected == BatchSize);
        return total;
    }
}
