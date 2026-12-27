using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace VaryoCms.Web.Support;

// The account that has just passed the password step and is waiting for its emailed code. Kept in an
// encrypted, short-lived cookie: the code step must never trust an email address posted by the client,
// or anyone who knows an address could guess codes for (or lock out) that account.
public sealed record PendingLogin(string Scope, int? TenantId, string Email, bool RememberMe, string? ReturnUrl);

public interface IPendingLoginStore
{
    void Save(HttpContext context, PendingLogin login);
    PendingLogin? Read(HttpContext context, string scope, int? tenantId);
    void Clear(HttpContext context);
}

public sealed class PendingLoginStore : IPendingLoginStore
{
    public const string TenantScope = "tenant";
    public const string SystemScope = "system";

    private const string CookieName = "varyo.pending-login";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly ITimeLimitedDataProtector _protector;

    public PendingLoginStore(IDataProtectionProvider provider)
        => _protector = provider.CreateProtector("VaryoCms.PendingLogin.v1").ToTimeLimitedDataProtector();

    public void Save(HttpContext context, PendingLogin login)
        => context.Response.Cookies.Append(CookieName,
            _protector.Protect(JsonSerializer.Serialize(login), Lifetime), Options(context));

    public PendingLogin? Read(HttpContext context, string scope, int? tenantId)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out string? raw) || string.IsNullOrEmpty(raw)) return null;
        try
        {
            var login = JsonSerializer.Deserialize<PendingLogin>(_protector.Unprotect(raw));
            return login is not null && login.Scope == scope && login.TenantId == tenantId ? login : null;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null;   // expired, tampered with, or from another key ring
        }
    }

    public void Clear(HttpContext context) => context.Response.Cookies.Delete(CookieName, Options(context));

    private static CookieOptions Options(HttpContext context) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Secure = context.Request.IsHttps,
        Path = "/"
    };
}
