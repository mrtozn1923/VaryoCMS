using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using VaryoCms.Application.Interfaces;
using VaryoCms.Web.Support;

namespace VaryoCms.Tests.Web;

public class SessionStampValidatorTests
{
    private readonly ISessionStampService _stamps = Substitute.For<ISessionStampService>();

    private async Task<bool> IsAcceptedAsync(params Claim[] claims)
    {
        var services = new ServiceCollection()
            .AddSingleton(_stamps)
            .AddSingleton(Substitute.For<IAuthenticationService>())
            .BuildServiceProvider();
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, scheme)), scheme);
        var context = new CookieValidatePrincipalContext(
            new DefaultHttpContext { RequestServices = services },
            new AuthenticationScheme(scheme, null, typeof(CookieAuthenticationHandler)),
            new CookieAuthenticationOptions(), ticket);

        await SessionStampValidator.ValidateAsync(context);
        return context.Principal is not null;
    }

    private static Claim[] User(string? stamp, string role = "Editor") => new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "5"), new Claim("TenantId", "1"), new Claim(ClaimTypes.Role, role),
        new Claim(SessionStampValidator.ClaimType, stamp ?? "")
    };

    [Fact]
    public async Task Session_with_the_current_stamp_is_accepted()
    {
        _stamps.GetUserStampAsync(1, 5, Arg.Any<CancellationToken>()).Returns("current");
        Assert.True(await IsAcceptedAsync(User("current")));
    }

    [Theory]
    [InlineData("old")]   // password or role changed
    [InlineData("")]      // cookie issued before stamps existed
    public async Task Session_with_an_outdated_stamp_is_rejected(string stamp)
    {
        _stamps.GetUserStampAsync(1, 5, Arg.Any<CancellationToken>()).Returns("current");
        Assert.False(await IsAcceptedAsync(User(stamp)));
    }

    [Fact]
    public async Task Session_of_a_deleted_account_is_rejected()
    {
        _stamps.GetUserStampAsync(1, 5, Arg.Any<CancellationToken>()).Returns((string?)null);
        Assert.False(await IsAcceptedAsync(User("current")));
    }

    [Fact]
    public async Task System_admin_is_checked_against_the_system_account()
    {
        _stamps.GetUserStampAsync(1, 5, Arg.Any<CancellationToken>()).Returns("tenant-stamp");
        _stamps.GetSystemAdminStampAsync(5, Arg.Any<CancellationToken>()).Returns("system-stamp");

        Assert.True(await IsAcceptedAsync(User("system-stamp", "SystemAdmin")));
        Assert.False(await IsAcceptedAsync(User("tenant-stamp", "SystemAdmin")));
    }
}
