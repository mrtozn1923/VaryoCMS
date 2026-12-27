using Microsoft.Extensions.Localization;
using NSubstitute;
using VaryoCms.Application.Common;
using VaryoCms.Application.Interfaces;
using VaryoCms.Application.Localization;
using VaryoCms.Application.Services;
using VaryoCms.Domain.Entities;
using VaryoCms.Domain.Interfaces.Repositories;
using Xunit;

namespace VaryoCms.Tests.Services;

public class MediaServiceUploadTests
{
    private static readonly byte[] Uploaded = [1, 2, 3, 4, 5, 6];

    private readonly IMediaRepository _repository = Substitute.For<IMediaRepository>();
    private readonly IFileStorageService _storage = Substitute.For<IFileStorageService>();
    private readonly IImageProcessor _images = Substitute.For<IImageProcessor>();
    private byte[] _stored = [];

    public MediaServiceUploadTests()
    {
        _images.TryReadDimensions(Arg.Any<Stream>()).Returns(new ImageDimensions(4000, 3000));
        _storage.SaveAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                using var copy = new MemoryStream();
                call.Arg<Stream>().CopyTo(copy);
                _stored = copy.ToArray();
                return new StoredFile("x.jpg", "/uploads/1/x.jpg", _stored.Length);
            });
    }

    private Task UploadAsync(MediaSettings settings, string contentType = "image/jpeg") =>
        new MediaService(_repository, _storage, _images, Substitute.For<ITenantContext>(),
                Substitute.For<IStringLocalizer<SharedResource>>(), Substitute.For<IAuditLogger>(), settings)
            .UploadAsync(new MemoryStream(Uploaded), "photo.jpg", contentType, Uploaded.Length);

    [Fact]
    public async Task OptimizedImage_ReplacesTheUpload_AndItsSizeIsRecorded()
    {
        _images.OptimizeForUpload(Arg.Any<Stream>(), 2560).Returns(new OptimizedImage([9, 9], 2560, 1920));

        await UploadAsync(new MediaSettings());

        Assert.Equal([9, 9], _stored);
        await _repository.Received(1).CreateAsync(
            Arg.Is<MediaAsset>(a => a.Width == 2560 && a.Height == 1920 && a.FileSizeBytes == 2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NothingToGain_StoresTheUploadedBytes()
    {
        _images.OptimizeForUpload(Arg.Any<Stream>(), Arg.Any<int>()).Returns((OptimizedImage?)null);

        await UploadAsync(new MediaSettings());

        Assert.Equal(Uploaded, _stored);
        await _repository.Received(1).CreateAsync(Arg.Is<MediaAsset>(a => a.Width == 4000), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TurnedOff_NeverTouchesTheImage()
    {
        await UploadAsync(new MediaSettings { OptimizeUploads = false });

        Assert.Equal(Uploaded, _stored);
        _images.DidNotReceiveWithAnyArgs().OptimizeForUpload(default!, default);
    }

    [Fact]
    public async Task OtherFiles_AreNotProcessed()
    {
        await UploadAsync(new MediaSettings(), "application/pdf");

        Assert.Equal(Uploaded, _stored);
        _images.DidNotReceiveWithAnyArgs().OptimizeForUpload(default!, default);
    }
}
