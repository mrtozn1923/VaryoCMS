using SkiaSharp;
using VaryoCms.Application.Common;
using VaryoCms.Infrastructure.Media;
using Xunit;

namespace VaryoCms.Tests.Media;

public class ImageProcessorResizeTests
{
    private readonly ImageProcessor _processor = new();

    [Fact]
    public void ResizeToWebp_KeepsAspectRatio()
    {
        byte[]? result = _processor.ResizeToWebp(new MemoryStream(TestImages.Encode(2400, 1260)), 800);

        using SKCodec codec = SKCodec.Create(new MemoryStream(result!));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal((800, 420), (codec.Info.Width, codec.Info.Height));
    }

    [Theory]
    [InlineData(400)]
    [InlineData(1200)]
    public void ResizeToWebp_NeverEnlarges(int width) =>
        Assert.Null(_processor.ResizeToWebp(new MemoryStream(TestImages.Encode(400, 300)), width));

    [Fact]
    public void ResizeToWebp_NotAnImage_ReturnsNull() =>
        Assert.Null(_processor.ResizeToWebp(new MemoryStream("not an image"u8.ToArray()), 100));

    // Stored as 200x100 with red on the left. Orientation 6 = "rotate 90° clockwise": shown as 100x200, red on top.
    [Fact]
    public void ResizeToWebp_AppliesExifOrientation()
    {
        byte[] jpeg = TestImages.WithOrientation(TestImages.Encode(200, 100, SKEncodedImageFormat.Jpeg), 6);

        byte[]? result = _processor.ResizeToWebp(new MemoryStream(jpeg), 50);

        using SKBitmap bitmap = SKBitmap.Decode(result);
        Assert.Equal((50, 100), (bitmap.Width, bitmap.Height));
        Assert.True(bitmap.GetPixel(25, 10).Red > 200, "red half must be on top");
        Assert.True(bitmap.GetPixel(25, 90).Blue > 200, "blue half must be at the bottom");
    }
}

public class ImageProcessorOptimizeTests
{
    private readonly ImageProcessor _processor = new();

    [Fact]
    public void LargePhoto_IsScaledToTheLongestEdge_AndStaysJpeg()
    {
        byte[] photo = TestImages.Encode(4000, 3000, SKEncodedImageFormat.Jpeg);

        OptimizedImage? result = _processor.OptimizeForUpload(new MemoryStream(photo), 2560);

        using SKCodec codec = SKCodec.Create(new MemoryStream(result!.Bytes));
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal((2560, 1920), (result.Width, result.Height));
        Assert.Equal((2560, 1920), (codec.Info.Width, codec.Info.Height));
        Assert.True(result.Bytes.Length < photo.Length);
    }

    [Fact]
    public void ZeroMaxEdge_KeepsTheDimensions()
    {
        byte[] photo = TestImages.Photo(800, 600);

        OptimizedImage? result = _processor.OptimizeForUpload(new MemoryStream(photo), 0);

        Assert.Equal((800, 600), (result!.Width, result.Height));
    }

    [Fact]
    public void RotatedPhoto_IsStoredUpright()
    {
        byte[] photo = TestImages.WithOrientation(TestImages.Photo(800, 400), 6);

        OptimizedImage? result = _processor.OptimizeForUpload(new MemoryStream(photo), 2560);

        Assert.Equal((400, 800), (result!.Width, result.Height));
        using SKBitmap bitmap = SKBitmap.Decode(result.Bytes);
        Assert.True(bitmap.GetPixel(200, 50).Red > bitmap.GetPixel(200, 50).Blue, "red half must be on top");
        Assert.True(bitmap.GetPixel(200, 750).Blue > bitmap.GetPixel(200, 750).Red, "blue half must be at the bottom");
    }

    [Fact]
    public void Png_IsReencodedLosslessly()
    {
        using var source = new SKBitmap(300, 200);
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 300; x++)
                source.SetPixel(x, y, new SKColor((byte)x, (byte)y, (byte)(x + y)));
        using var pixels = source.PeekPixels();
        using SKData uncompressed = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.NoFilters, 0));

        OptimizedImage? result = _processor.OptimizeForUpload(uncompressed.AsStream(), 2560);

        using SKBitmap decoded = SKBitmap.Decode(result!.Bytes);
        Assert.Equal(source.Pixels, decoded.Pixels);
        Assert.True(result.Bytes.Length < uncompressed.Size / 2);
    }

    [Fact]
    public void AlreadySmallFile_IsKept_AndTheStreamIsRewound()
    {
        var stream = new MemoryStream(TestImages.Noise(200, 200));

        Assert.Null(_processor.OptimizeForUpload(stream, 2560));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public void AnimatedPng_IsKept()
    {
        byte[] png = TestImages.Encode(4000, 100);
        // Skia ignores the unknown chunk; its presence right after IHDR (offset 33) marks an animation.
        byte[] animated = [.. png[..33], 0, 0, 0, 8, .. "acTL"u8, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, .. png[33..]];

        Assert.Null(_processor.OptimizeForUpload(new MemoryStream(animated), 1000));
        Assert.Null(_processor.ResizeToWebp(new MemoryStream(animated), 1000));
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void OtherFormats_AreKept(SKEncodedImageFormat format) =>
        Assert.Null(_processor.OptimizeForUpload(new MemoryStream(TestImages.Encode(4000, 100, format)), 1000));

    [Fact]
    public void NotAnImage_IsKept() =>
        Assert.Null(_processor.OptimizeForUpload(new MemoryStream("not an image"u8.ToArray()), 2560));
}

internal static class TestImages
{
    // Left half red, right half blue.
    public static byte[] Encode(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            canvas.DrawRect(0, 0, width / 2f, height, new SKPaint { Color = SKColors.Red });
        }
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(format, 100);
        return data.ToArray();
    }

    // Grainy like a camera image, saved at maximum quality: left half reddish, right half bluish.
    public static byte[] Photo(int width, int height)
    {
        var random = new Random(1);
        using var bitmap = new SKBitmap(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                byte strong = (byte)random.Next(180, 256), weak = (byte)random.Next(0, 60);
                bitmap.SetPixel(x, y, x < width / 2 ? new SKColor(strong, weak, weak) : new SKColor(weak, weak, strong));
            }
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        return data.ToArray();
    }

    // Incompressible pixels, so that a smaller variant really is smaller than the PNG.
    public static byte[] Noise(int width, int height)
    {
        var random = new Random(1);
        using var bitmap = new SKBitmap(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bitmap.SetPixel(x, y, new SKColor((uint)random.Next() | 0xFF000000));
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // Inserts a minimal EXIF segment (one tag: orientation) right after the JPEG start marker.
    public static byte[] WithOrientation(byte[] jpeg, byte orientation)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 0x2A, 0, 0, 0, 8, 0, 1,
            0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0,
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }
}
