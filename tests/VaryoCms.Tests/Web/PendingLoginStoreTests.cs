using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using VaryoCms.Web.Support;

namespace VaryoCms.Tests.Web;

public class PendingLoginStoreTests
{
    private readonly PendingLoginStore _sut = new(new EphemeralDataProtectionProvider());

    private static readonly PendingLogin Login = new(PendingLoginStore.TenantScope, 1, "user@test.com", true, "/admin");

    // Saves the login and returns a request that carries the resulting cookie back.
    private HttpContext NextRequest(PendingLogin login, Func<string, string>? tamper = null)
    {
        var first = new DefaultHttpContext();
        _sut.Save(first, login);
        string cookie = first.Response.Headers.SetCookie.ToString().Split(';')[0];
        var next = new DefaultHttpContext();
        next.Request.Headers.Cookie = tamper is null ? cookie : tamper(cookie);
        return next;
    }

    [Fact]
    public void Saved_login_is_read_back()
        => Assert.Equal(Login, _sut.Read(NextRequest(Login), PendingLoginStore.TenantScope, 1));

    [Fact]
    public void Cookie_is_http_only_and_does_not_reveal_the_email()
    {
        var context = new DefaultHttpContext();
        _sut.Save(context, Login);

        string header = context.Response.Headers.SetCookie.ToString();
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("user", header.Split(';')[0].Split('=')[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Login_of_another_tenant_or_scope_is_ignored()
    {
        Assert.Null(_sut.Read(NextRequest(Login), PendingLoginStore.TenantScope, 2));
        Assert.Null(_sut.Read(NextRequest(Login), PendingLoginStore.SystemScope, null));
    }

    [Fact]
    public void Missing_or_tampered_cookie_is_ignored()
    {
        Assert.Null(_sut.Read(new DefaultHttpContext(), PendingLoginStore.TenantScope, 1));
        Assert.Null(_sut.Read(NextRequest(Login, c => c + "x"), PendingLoginStore.TenantScope, 1));
    }
}
