using Microsoft.Extensions.Logging.Abstractions;
using VaryoCms.Application.Common;
using VaryoCms.Infrastructure.Media;
using Xunit;

namespace VaryoCms.Tests.Media;

public sealed class ImageVariantServiceTests : IDisposable
{
    private const string Name = "0123456789abcdef0123456789abcdef";
    private const string Url = $"/uploads/7/{Name}.png";

    private readonly string _root = Directory.CreateTempSubdirectory("varyo-variants-").FullName;

    public ImageVariantServiceTests() => Directory.CreateDirectory(Path.Combine(_root, "wwwroot", "uploads", "7"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Original => Path.Combine(_root, "wwwroot", "uploads", "7", $"{Name}.png");
    private string Cached(int width) => Path.Combine(_root, "media-cache", "7", $"{Name}-{width}.webp");

    private ImageVariantService Create(int[]? widths = null) => new(
        Path.Combine(_root, "wwwroot"), _root, new MediaSettings { VariantWidths = widths },
        new ImageProcessor(), NullLogger<ImageVariantService>.Instance);

    [Theory]
    [InlineData(1, 480)]
    [InlineData(480, 480)]
    [InlineData(481, 800)]
    public async Task RequestedWidth_IsRoundedUpToAnOfferedWidth(int requested, int expected)
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));

        Assert.Equal(Cached(expected), await Create().GetPathAsync(Url, requested));
        Assert.True(new FileInfo(Cached(expected)).Length > 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(5000)]
    public async Task WidthOutsideTheOfferedRange_ServesTheOriginal(int requested)
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));

        Assert.Null(await Create().GetPathAsync(Url, requested));
        Assert.False(Directory.Exists(Path.Combine(_root, "media-cache")));
    }

    [Fact]
    public async Task EmptyWidthList_TurnsTheFeatureOff()
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));

        Assert.Null(await Create([]).GetPathAsync(Url, 480));
    }

    [Theory]
    [InlineData("/uploads/7/../../appsettings.json")]
    [InlineData($"/uploads/7/..%2f{Name}.png")]
    [InlineData("/uploads/7/photo.png")]
    [InlineData($"/uploads/7/{Name}.pdf")]
    [InlineData($"/other/7/{Name}.png")]
    public async Task UnexpectedPath_ServesTheOriginal(string path) => Assert.Null(await Create().GetPathAsync(path, 480));

    [Fact]
    public async Task ImageNotWiderThanRequested_IsRememberedAsOriginal()
    {
        File.WriteAllBytes(Original, TestImages.Noise(300, 100));
        ImageVariantService service = Create();

        Assert.Null(await service.GetPathAsync(Url, 480));
        Assert.Equal(0, new FileInfo(Cached(480)).Length);
        Assert.Null(await service.GetPathAsync(Url, 480));
    }

    [Fact]
    public async Task DeletedOriginal_StopsServingItsVariants()
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));
        ImageVariantService service = Create();
        Assert.NotNull(await service.GetPathAsync(Url, 480));

        File.Delete(Original);

        Assert.Null(await service.GetPathAsync(Url, 480));
        Assert.Equal(1, service.RemoveOrphans());
        Assert.False(File.Exists(Cached(480)));
    }

    [Fact]
    public async Task RemoveOrphans_KeepsVariantsOfExistingImages()
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));
        ImageVariantService service = Create();
        await service.GetPathAsync(Url, 480);

        Assert.Equal(0, service.RemoveOrphans());
        Assert.True(File.Exists(Cached(480)));
    }

    [Fact]
    public async Task ParallelRequests_ProduceOneFile()
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));
        ImageVariantService service = Create();

        string?[] results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => service.GetPathAsync(Url, 480)));

        Assert.All(results, r => Assert.Equal(Cached(480), r));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Cached(480))!));
    }

    [Fact]
    public async Task CreateAll_WritesEveryOfferedWidth()
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));

        await Create().CreateAllAsync(Url);

        Assert.True(new FileInfo(Cached(480)).Length > 0);
        Assert.True(new FileInfo(Cached(800)).Length > 0);
        Assert.Equal(0, new FileInfo(Cached(1200)).Length);   // not wider than 1200: the original is served
        Assert.Equal(0, new FileInfo(Cached(1600)).Length);
    }

    [Fact]
    public async Task CreateAll_IgnoresUnreadableImages()
    {
        File.WriteAllText(Original, "not an image");

        await Create().CreateAllAsync(Url);

        Assert.Null(await Create().GetPathAsync(Url, 480));
    }

    [Fact]
    public async Task UnwritableCache_FallsBackToTheOriginal()
    {
        File.WriteAllBytes(Original, TestImages.Noise(1000, 500));
        File.WriteAllText(Path.Combine(_root, "media-cache"), "a file where the folder should be");

        Assert.Null(await Create().GetPathAsync(Url, 480));
    }
}
