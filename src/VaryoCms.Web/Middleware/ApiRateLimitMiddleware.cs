using VaryoCms.Domain.Interfaces.Repositories;
using VaryoCms.Application.Interfaces;
using VaryoCms.Web.Support;
using Microsoft.Extensions.Caching.Memory;

namespace VaryoCms.Web.Middleware;

// Fixed-window (per minute) in-memory rate limiter for the public API (/api/v1 and /api/docs).
// The limit per (tenant, content type) comes from api_configurations.rate_limit_per_min (cached 60 s).
// Counters use the RESOLVED ids, not the URL text: SQL Server compares slugs case-insensitively, so
// counting by URL would give /blog-post, /Blog-Post, /BLOG-POST a fresh allowance each.
public class ApiRateLimitMiddleware
{
    // Shared by everything that does not map to a configured API (unknown slugs, API docs): these requests
    // cost a lookup but earn nothing, so one small per-client bucket covers all of them.
    private const int UnresolvedLimitPerMinute = 60;
    private const int MaxSlugLength = 200;

    private readonly RequestDelegate _next;
    private readonly IMemoryCache _cache;

    public ApiRateLimitMiddleware(RequestDelegate next, IMemoryCache cache)
    {
        _next = next;
        _cache = cache;
    }

    public async Task InvokeAsync(HttpContext context, ITenantStore tenantStore, IPublicApiRepository repo)
    {
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api"))
        {
            await _next(context);
            return;
        }

        string client = ClientKey.From(context.Connection.RemoteIpAddress);
        string unresolvedKey = $"rl:unresolved:{client}";

        // Already over the shared bucket: stop before any lookup or cache write for yet another random slug.
        if (_cache.TryGetValue(unresolvedKey, out RateCounter? spent) && spent!.Count > UnresolvedLimitPerMinute)
        {
            Reject(context);
            return;
        }

        var target = path.StartsWithSegments("/api/v1") ? await ResolveAsync(path.Value!, tenantStore, repo) : null;
        int limit = target?.Limit ?? UnresolvedLimitPerMinute;
        string counterKey = target is null ? unresolvedKey : $"rl:{target.TenantId}:{target.ContentTypeId}:{client}";

        var counter = _cache.GetOrCreate(counterKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);   // window; not reset on increment
            return new RateCounter();
        })!;
        int count = Interlocked.Increment(ref counter.Count);

        context.Response.Headers["X-RateLimit-Limit"] = limit.ToString();
        context.Response.Headers["X-RateLimit-Remaining"] = Math.Max(0, limit - count).ToString();

        if (count > limit)
        {
            Reject(context);
            return;
        }

        await _next(context);
    }

    // /api/v1/{tenant}/{contentType}/...  → null when there is no enabled API config behind the route.
    private async Task<RateTarget?> ResolveAsync(string path, ITenantStore tenantStore, IPublicApiRepository repo)
    {
        var segments = path.Trim('/').Split('/');
        if (segments.Length < 4) return null;
        string tenantSlug = segments[2].Trim().ToLowerInvariant();
        string contentTypeSlug = segments[3].Trim().ToLowerInvariant();
        if (tenantSlug.Length > MaxSlugLength || contentTypeSlug.Length > MaxSlugLength) return null;

        return await _cache.GetOrCreateAsync($"rl-target:{tenantSlug}:{contentTypeSlug}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            var tenant = await tenantStore.FindBySlugAsync(tenantSlug);
            if (tenant is null) return null;
            var config = await repo.GetEnabledConfigAsync(tenant.Id, contentTypeSlug);
            return config is null
                ? null
                : new RateTarget(tenant.Id, config.ContentTypeId, config.RateLimitPerMin is > 0 and int l ? l : UnresolvedLimitPerMinute);
        });
    }

    private static void Reject(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers["Retry-After"] = "60";
    }

    private sealed record RateTarget(int TenantId, int ContentTypeId, int Limit);

    private sealed class RateCounter
    {
        public int Count;
    }
}
