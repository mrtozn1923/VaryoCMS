using VaryoCms.Application.Common;
using VaryoCms.Application.Interfaces;
using SkiaSharp;

namespace VaryoCms.Infrastructure.Media;

public class ImageProcessor : IImageProcessor
{
    public ImageDimensions? TryReadDimensions(Stream content)
    {
        try
        {
            // Copy to a MemoryStream that SkiaSharp can own and dispose freely.
            // Reset the original stream BEFORE handing the copy to SkiaSharp so
            // subsequent callers (e.g. file storage) can still read the original.
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            copy.Position = 0;
            if (content.CanSeek) content.Position = 0;

            using SKCodec? codec = SKCodec.Create(copy);
            if (codec is null) return null;
            SKImageInfo info = codec.Info;
            return new ImageDimensions(info.Width, info.Height);
        }
        catch
        {
            return null;
        }
    }

    // A few KB of compressed data can expand to gigabytes of pixels; read the header first and refuse.
    private const long MaxPixels = 60_000_000;

    private static void EnsureDecodable(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using SKCodec? codec = SKCodec.Create(data);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
            throw new InvalidOperationException("Could not decode image.");
    }

    public CroppedImage Crop(Stream input, int x, int y, int width, int height)
    {
        // Buffer once: SkiaSharp needs the stream for format detection and then again for decoding.
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();

        SKEncodedImageFormat format = DetectFormat(bytes);

        EnsureDecodable(bytes);
        using SKBitmap? source = SKBitmap.Decode(bytes);
        if (source is null) throw new InvalidOperationException("Could not decode image.");

        // Clamp crop rectangle to bitmap bounds.
        x = Math.Clamp(x, 0, source.Width - 1);
        y = Math.Clamp(y, 0, source.Height - 1);
        width = Math.Clamp(width, 1, source.Width - x);
        height = Math.Clamp(height, 1, source.Height - y);

        using var dest = new SKBitmap(source.Info.WithSize(width, height));
        using (var canvas = new SKCanvas(dest))
            canvas.DrawBitmap(source,
                SKRect.Create(x, y, width, height),
                SKRect.Create(0, 0, width, height));

        using SKImage image = SKImage.FromBitmap(dest);
        int quality = format == SKEncodedImageFormat.Jpeg ? 90 : 100;
        using SKData encoded = image.Encode(format, quality);
        return new CroppedImage(encoded.ToArray(), width, height);
    }

    // Variants are generated on public requests, so the decode budget is tighter than for an editor's crop.
    private const long MaxVariantPixels = 40_000_000;
    private const int WebpQuality = 80;

    // Uploads: indistinguishable from the original at normal viewing size.
    private const int JpegUploadQuality = 88;
    // Below this saving the uploaded bytes are kept: re-encoding would only cost quality.
    private const double MinUploadSaving = 0.10;

    public byte[]? ResizeToWebp(Stream input, int width)
    {
        using SKData? data = SKData.Create(input);
        using SKCodec? codec = data is null ? null : SKCodec.Create(data);
        if (codec is null || IsAnimated(codec, data!) || PixelCount(codec) > MaxVariantPixels) return null;

        (int displayWidth, int displayHeight) = DisplaySize(codec);
        if (width >= displayWidth) return null;

        using SKBitmap? bitmap = DecodeUpright(codec, width, ScaleEdge(displayHeight, width, displayWidth));
        return bitmap is null ? null : Encode(bitmap, pixels =>
            pixels.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, WebpQuality)));
    }

    public OptimizedImage? OptimizeForUpload(Stream input, int maxEdge)
    {
        using SKData? data = SKData.Create(input);
        if (input.CanSeek) input.Position = 0;
        using SKCodec? codec = data is null ? null : SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png)
            || IsAnimated(codec, data!) || PixelCount(codec) > MaxPixels)
            return null;

        (int width, int height) = DisplaySize(codec);
        int longest = Math.Max(width, height);
        if (maxEdge > 0 && longest > maxEdge)
            (width, height) = (ScaleEdge(width, maxEdge, longest), ScaleEdge(height, maxEdge, longest));

        using SKBitmap? bitmap = DecodeUpright(codec, width, height);
        if (bitmap is null) return null;

        byte[] encoded = Encode(bitmap, pixels => codec.EncodedFormat == SKEncodedImageFormat.Jpeg
            ? pixels.Encode(new SKJpegEncoderOptions(JpegUploadQuality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore))
            : pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, zLibLevel: 9)));
        return encoded.Length > 0 && encoded.Length <= data!.Size * (1 - MinUploadSaving)
            ? new OptimizedImage(encoded, width, height)
            : null;
    }

    private static long PixelCount(SKCodec codec) => (long)codec.Info.Width * codec.Info.Height;

    private static int ScaleEdge(int edge, int numerator, int denominator) =>
        Math.Max(1, (int)Math.Round(edge * (double)numerator / denominator));

    // Skia does not see APNG frames and would silently keep only the first one; "acTL" marks an animated PNG.
    private static bool IsAnimated(SKCodec codec, SKData data) => codec.FrameCount > 1
        || (codec.EncodedFormat == SKEncodedImageFormat.Png
            && data.AsSpan()[..(int)Math.Min(data.Size, 4096)].IndexOf("acTL"u8) >= 0);

    private static bool SwapsAxes(SKEncodedOrigin origin) => origin is SKEncodedOrigin.LeftTop
        or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    // Size as shown on screen, i.e. after the EXIF orientation is applied.
    private static (int Width, int Height) DisplaySize(SKCodec codec) => SwapsAxes(codec.EncodedOrigin)
        ? (codec.Info.Height, codec.Info.Width)
        : (codec.Info.Width, codec.Info.Height);

    // Decodes to sRGB at the given display size with the EXIF orientation applied.
    private static SKBitmap? DecodeUpright(SKCodec codec, int width, int height)
    {
        SKAlphaType alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, alpha, SKColorSpace.CreateSrgb());
        SKBitmap? bitmap = SKBitmap.Decode(codec, info);
        if (bitmap is null) return null;

        SKEncodedOrigin origin = codec.EncodedOrigin;
        (int storedWidth, int storedHeight) = SwapsAxes(origin) ? (height, width) : (width, height);
        if ((storedWidth, storedHeight) != (bitmap.Width, bitmap.Height))
        {
            SKBitmap? scaled = bitmap.Resize(info.WithSize(storedWidth, storedHeight), SKFilterQuality.High);
            bitmap.Dispose();
            if (scaled is null) return null;
            bitmap = scaled;
        }
        if (origin == SKEncodedOrigin.TopLeft) return bitmap;

        var upright = new SKBitmap(info.WithSize(width, height));
        using (var canvas = new SKCanvas(upright))
        {
            canvas.SetMatrix(OrientationMatrix(origin, width, height));
            canvas.DrawBitmap(bitmap, 0, 0);
        }
        bitmap.Dispose();
        return upright;
    }

    // Untagged pixels mean sRGB everywhere, so no colour profile has to be embedded in every file.
    private static byte[] Encode(SKBitmap bitmap, Func<SKPixmap, SKData?> encoder)
    {
        using var pixels = new SKPixmap(bitmap.Info.WithColorSpace(null), bitmap.GetPixels(), bitmap.RowBytes);
        using SKData? encoded = encoder(pixels);
        return encoded?.ToArray() ?? [];
    }

    // Maps stored pixels to the upright image of size (w, h) for each EXIF orientation.
    private static SKMatrix OrientationMatrix(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight    => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft  => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop     => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop    => new SKMatrix(0, -1, w, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, w, -1, 0, h, 0, 0, 1),
        SKEncodedOrigin.LeftBottom  => new SKMatrix(0, 1, 0, -1, 0, h, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    private static SKEncodedImageFormat DetectFormat(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using SKCodec? codec = SKCodec.Create(ms);
        return codec?.EncodedFormat ?? SKEncodedImageFormat.Jpeg;
    }
}
