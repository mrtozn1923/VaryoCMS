using Dapper;
using VaryoCms.Domain.Interfaces.Repositories;

namespace VaryoCms.Infrastructure.Persistence.Repositories;

public class SessionStampRepository : BaseRepository, ISessionStampRepository
{
    public SessionStampRepository(IDbConnectionFactory connectionFactory) : base(connectionFactory) { }

    public async Task<string?> GetUserSourceAsync(int tenantId, int userId, CancellationToken ct = default)
    {
        using var conn = CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition(
            @"SELECT CONCAT(password_hash, '|', role) FROM users
              WHERE id = @Id AND tenant_id = @TenantId AND is_active = 1 AND is_deleted = 0",
            new { Id = userId, TenantId = tenantId }, cancellationToken: ct));
    }

    public async Task<string?> GetSystemAdminSourceAsync(int adminId, CancellationToken ct = default)
    {
        using var conn = CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<string?>(new CommandDefinition(
            @"SELECT CONCAT(password_hash, '|SystemAdmin') FROM system_admins
              WHERE id = @Id AND is_active = 1 AND is_deleted = 0",
            new { Id = adminId }, cancellationToken: ct));
    }
}
