namespace VaryoCms.Application.Interfaces;

// Smaller WebP versions of uploaded images, created on first request and kept on disk ("?w=800").
public interface IImageVariantService
{
    // Physical path of the variant, or null when the original file should be served instead.
    Task<string?> GetPathAsync(string uploadPath, int requestedWidth, CancellationToken ct = default);

    // Deletes variants whose original file no longer exists. Returns the number of deleted files.
    int RemoveOrphans();
}
