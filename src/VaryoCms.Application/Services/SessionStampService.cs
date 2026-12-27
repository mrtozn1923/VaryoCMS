using System.Security.Cryptography;
using System.Text;
using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Interfaces.Repositories;

namespace VaryoCms.Application.Services;

public class SessionStampService : ISessionStampService
{
    // Upper bound for how long a revoked session can keep working.
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private readonly ISessionStampRepository _repo;
    private readonly IResponseCache _cache;

    public SessionStampService(ISessionStampRepository repo, IResponseCache cache)
    {
        _repo = repo;
        _cache = cache;
    }

    public Task<string?> GetUserStampAsync(int tenantId, int userId, CancellationToken ct = default)
        => GetAsync(Key(tenantId, userId), () => _repo.GetUserSourceAsync(tenantId, userId, ct));

    public Task<string?> GetSystemAdminStampAsync(int adminId, CancellationToken ct = default)
        => GetAsync(Key(null, adminId), () => _repo.GetSystemAdminSourceAsync(adminId, ct));

    public void Invalidate(int? tenantId, int userId) => _cache.RemoveByPrefix(Key(tenantId, userId));

    private async Task<string?> GetAsync(string key, Func<Task<string?>> load)
    {
        if (_cache.TryGet<string>(key, out var cached)) return string.IsNullOrEmpty(cached) ? null : cached;

        string? source = await load();
        string stamp = source is null
            ? string.Empty
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..32];
        _cache.Set(key, stamp, CacheDuration);
        return source is null ? null : stamp;
    }

    // The closing ";" keeps prefix removal of user 5 from also hitting user 55.
    private static string Key(int? tenantId, int userId) => $"session-stamp:{tenantId?.ToString() ?? "system"}:{userId};";
}
