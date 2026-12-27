using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using VaryoCms.Application.Common;
using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Entities;
using VaryoCms.Domain.Interfaces.Repositories;
using VaryoCms.Web.Middleware;

namespace VaryoCms.Tests.Web;

public class ApiRateLimitMiddlewareTests
{
    private readonly ITenantStore _tenants = Substitute.For<ITenantStore>();
    private readonly IPublicApiRepository _repo = Substitute.For<IPublicApiRepository>();
    private readonly ApiRateLimitMiddleware _sut =
        new(_ => Task.CompletedTask, new MemoryCache(new MemoryCacheOptions()));

    public ApiRateLimitMiddlewareTests()
    {
        _tenants.FindBySlugAsync("acme", Arg.Any<CancellationToken>()).Returns(new TenantInfo(1, "acme", "Acme", "tr"));
        _repo.GetEnabledConfigAsync(1, "blog", Arg.Any<CancellationToken>())
            .Returns(new ApiConfiguration { Id = 9, ContentTypeId = 10, IsEnabled = true, RateLimitPerMin = 3 });
    }

    private async Task<int> SendAsync(string path, string ip = "203.0.113.7")
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        await _sut.InvokeAsync(context, _tenants, _repo);
        return context.Response.StatusCode;
    }

    [Fact]
    public async Task Changing_the_letter_case_of_the_slug_does_not_reset_the_limit()
    {
        Assert.Equal(200, await SendAsync("/api/v1/acme/blog"));
        Assert.Equal(200, await SendAsync("/api/v1/acme/Blog"));
        Assert.Equal(200, await SendAsync("/API/v1/ACME/BLOG/slug/x"));
        Assert.Equal(429, await SendAsync("/api/v1/acme/bLOG"));
    }

    [Fact]
    public async Task Clients_are_limited_separately()
    {
        for (int i = 0; i < 4; i++) await SendAsync("/api/v1/acme/blog");

        Assert.Equal(200, await SendAsync("/api/v1/acme/blog", "203.0.113.8"));
    }

    [Fact]
    public async Task Unknown_slugs_share_one_bucket_and_stop_reaching_the_database()
    {
        for (int i = 0; i < 60; i++) Assert.Equal(200, await SendAsync($"/api/v1/acme/random-{i}"));

        Assert.Equal(429, await SendAsync("/api/v1/acme/random-60"));
        _repo.ClearReceivedCalls();
        Assert.Equal(429, await SendAsync("/api/v1/acme/random-61"));
        await _repo.DidNotReceive().GetEnabledConfigAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Api_docs_are_limited_and_other_paths_are_not()
    {
        for (int i = 0; i < 60; i++) await SendAsync("/api/docs/acme/manifest");
        Assert.Equal(429, await SendAsync("/api/docs/acme/manifest"));

        for (int i = 0; i < 100; i++) Assert.Equal(200, await SendAsync("/admin"));
    }
}
