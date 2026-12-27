using Microsoft.AspNetCore.Http;
using NSubstitute;
using VaryoCms.Application.Interfaces;
using VaryoCms.Web.Middleware;
using Xunit;

namespace VaryoCms.Tests.Web;

public sealed class ImageVariantMiddlewareTests : IDisposable
{
    private readonly IImageVariantService _variants = Substitute.For<IImageVariantService>();
    private readonly string _file = Path.GetTempFileName();
    private bool _nextCalled;

    public ImageVariantMiddlewareTests() => File.WriteAllBytes(_file, [1, 2, 3]);

    public void Dispose() => File.Delete(_file);

    private async Task<HttpContext> RunAsync(string path, string query, string accept = "image/webp,*/*", string method = "GET")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        context.Request.Headers.Accept = accept;
        context.Response.Body = new MemoryStream();
        await new ImageVariantMiddleware(_ => { _nextCalled = true; return Task.CompletedTask; }, _variants).InvokeAsync(context);
        return context;
    }

    [Fact]
    public async Task Variant_IsServedWithUploadHeaders()
    {
        _variants.GetPathAsync("/uploads/1/a.png", 800, Arg.Any<CancellationToken>()).Returns(_file);

        HttpContext context = await RunAsync("/uploads/1/a.png", "?w=800");

        Assert.False(_nextCalled);
        Assert.Equal("image/webp", context.Response.ContentType);
        Assert.Equal(3, context.Response.Body.Length);
        Assert.Equal("Accept", context.Response.Headers.Vary);
        Assert.Equal("nosniff", context.Response.Headers.XContentTypeOptions);
        Assert.Contains("sandbox", context.Response.Headers.ContentSecurityPolicy.ToString());
        Assert.Contains("immutable", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task HeadRequest_HasLengthButNoBody()
    {
        _variants.GetPathAsync(Arg.Any<string>(), 800, Arg.Any<CancellationToken>()).Returns(_file);

        HttpContext context = await RunAsync("/uploads/1/a.png", "?w=800", method: "HEAD");

        Assert.Equal(3, context.Response.ContentLength);
        Assert.Equal(0, context.Response.Body.Length);
    }

    [Fact]
    public async Task BrowserWithoutWebp_GetsTheOriginal_ButTheAnswerStillVaries()
    {
        HttpContext context = await RunAsync("/uploads/1/a.png", "?w=800", accept: "image/png");

        Assert.True(_nextCalled);
        Assert.Equal("Accept", context.Response.Headers.Vary);
        await _variants.DidNotReceiveWithAnyArgs().GetPathAsync(default!, default, default);
    }

    [Theory]
    [InlineData("/uploads/1/a.png", "", "GET")]
    [InlineData("/uploads/1/a.png", "?w=abc", "GET")]
    [InlineData("/admin/media", "?w=800", "GET")]
    [InlineData("/uploads/1/a.png", "?w=800", "POST")]
    public async Task OtherRequests_PassThroughUntouched(string path, string query, string method)
    {
        HttpContext context = await RunAsync(path, query, method: method);

        Assert.True(_nextCalled);
        Assert.False(context.Response.Headers.ContainsKey("Vary"));
        await _variants.DidNotReceiveWithAnyArgs().GetPathAsync(default!, default, default);
    }
}
