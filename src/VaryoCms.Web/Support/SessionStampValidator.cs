using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Enums;

namespace VaryoCms.Web.Support;

// Makes cookie sessions revocable: the cookie carries a stamp derived from the account's password, role and
// active flag, and it is compared with the current one while the session is used. Changing the password,
// changing the role, deactivating or deleting the account ends its sessions within a minute.
public static class SessionStampValidator
{
    public const string ClaimType = "SessionStamp";

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var stamps = context.HttpContext.RequestServices.GetRequiredService<ISessionStampService>();
        string? current = await GetCurrentAsync(context.Principal, stamps, context.HttpContext.RequestAborted);
        string? claimed = context.Principal?.FindFirst(ClaimType)?.Value;

        if (string.IsNullOrEmpty(claimed) || !string.Equals(claimed, current, StringComparison.Ordinal))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }

    // Re-issues the caller's own cookie after a password change, keeping its other claims and lifetime.
    public static async Task RenewAsync(HttpContext http, ISessionStampService stamps, CancellationToken ct)
    {
        var session = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (session.Principal is null || ReadIds(session.Principal) is not { } ids) return;

        stamps.Invalidate(ids.TenantId, ids.UserId);
        string stamp = await GetCurrentAsync(session.Principal, stamps, ct) ?? string.Empty;

        var claims = session.Principal.Claims.Where(c => c.Type != ClaimType).Append(new Claim(ClaimType, stamp));
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity), session.Properties);
    }

    private static async Task<string?> GetCurrentAsync(
        ClaimsPrincipal? principal, ISessionStampService stamps, CancellationToken ct)
    {
        if (principal is null || ReadIds(principal) is not { } ids) return null;
        return ids.TenantId is int tenantId
            ? await stamps.GetUserStampAsync(tenantId, ids.UserId, ct)
            : await stamps.GetSystemAdminStampAsync(ids.UserId, ct);
    }

    // TenantId is null only for a platform SystemAdmin.
    private static (int? TenantId, int UserId)? ReadIds(ClaimsPrincipal principal)
    {
        if (!TryInt(principal, ClaimTypes.NameIdentifier, out int userId)) return null;
        if (principal.IsInRole(nameof(UserRole.SystemAdmin))) return (null, userId);
        return TryInt(principal, "TenantId", out int tenantId) ? (tenantId, userId) : null;
    }

    private static bool TryInt(ClaimsPrincipal principal, string type, out int value)
        => int.TryParse(principal.FindFirst(type)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
