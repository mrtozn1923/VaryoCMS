namespace VaryoCms.Application.Common;

// Bound from appsettings.json section "Media".
// PublicBaseUrl (e.g. "https://cms.example.com") is prefixed onto the relative
// media_assets.file_path so URLs resolve correctly for consumers on a different
// origin (public API clients, RichText <img src> embeds). Empty = keep relative
// (fine when the consumer shares the CMS's own origin, e.g. local admin UI).
public class MediaSettings
{
    public string PublicBaseUrl { get; set; } = "";

    // Re-encode uploaded JPEG/PNG images without visible loss; the upload is kept as it is when that saves nothing.
    public bool OptimizeUploads { get; set; } = true;

    // Longest edge of an optimised upload in pixels; larger photos are scaled down. 0 = never scale.
    public int MaxImageEdge { get; set; } = 2560;

    // Widths offered by "/uploads/...?w=N". A request is rounded up to the next one, so the number of files
    // that can ever be generated per image is fixed. Empty array = feature off.
    // Null here (not a default list) because the configuration binder appends to existing arrays.
    public int[]? VariantWidths { get; set; }

    public static readonly int[] DefaultVariantWidths = [480, 800, 1200, 1600];

    // Folder of the generated files; relative paths are resolved from the content root. Safe to delete anytime.
    public string VariantCachePath { get; set; } = "media-cache";

    // Prefixes PublicBaseUrl onto a relative media path. No-op if PublicBaseUrl isn't a real
    // http(s) URL (unset, or still the appsettings.Production.json placeholder), the path is
    // null/empty, or the path is already absolute.
    public string? ToAbsolute(string? relativeUrl)
    {
        if (string.IsNullOrEmpty(relativeUrl)) return relativeUrl;
        if (relativeUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            relativeUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return relativeUrl;
        if (!PublicBaseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !PublicBaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return relativeUrl;
        return PublicBaseUrl.TrimEnd('/') + "/" + relativeUrl.TrimStart('/');
    }
}
