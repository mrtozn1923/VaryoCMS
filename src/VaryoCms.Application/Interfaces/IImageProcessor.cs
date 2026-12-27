using VaryoCms.Application.Common;

namespace VaryoCms.Application.Interfaces;

// Inspects/transforms images. Implemented by Infrastructure (SixLabors.ImageSharp).
public interface IImageProcessor
{
    // Returns the image's dimensions, or null if the stream is not a recognised image.
    // Does not dispose the stream; resets position to 0 before returning.
    ImageDimensions? TryReadDimensions(Stream content);

    // Crops the image to the given rectangle (clamped to bounds), preserving format. Throws on a non-image stream.
    CroppedImage Crop(Stream input, int x, int y, int width, int height);

    // Scales the image down to the given width (aspect ratio kept, EXIF orientation applied) and encodes it as
    // WebP. Null when there is nothing to gain: not an image, animated, too large to decode safely, or already
    // no wider than the requested width.
    byte[]? ResizeToWebp(Stream input, int width);

    // Re-encodes an upload in its own format without visible loss: JPEG at high quality, PNG losslessly. The longest
    // edge is limited to maxEdge pixels (0 = unlimited). Null when the upload should be stored as it is (other
    // formats, animations, or no real saving). Does not dispose the stream; resets position to 0 before returning.
    OptimizedImage? OptimizeForUpload(Stream input, int maxEdge);
}
