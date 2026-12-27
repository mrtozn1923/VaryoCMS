namespace VaryoCms.Application.Interfaces;

// Smaller WebP versions of uploaded images ("?w=800"), created at upload and kept on disk.
// A version that is missing, e.g. for an older upload, is created on its first request.
public interface IImageVariantService
{
    // Physical path of the variant, or null when the original file should be served instead.
    Task<string?> GetPathAsync(string uploadPath, int requestedWidth, CancellationToken ct = default);

    // Creates every offered width of a newly stored image. Never throws: an upload must not fail because of it.
    Task CreateAllAsync(string uploadPath);

    // Deletes variants whose original file no longer exists. Returns the number of deleted files.
    int RemoveOrphans();
}
