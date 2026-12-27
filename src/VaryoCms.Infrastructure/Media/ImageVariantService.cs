using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using VaryoCms.Application.Common;
using VaryoCms.Application.Interfaces;

namespace VaryoCms.Infrastructure.Media;

public sealed partial class ImageVariantService : IImageVariantService
{
    // Only names written by LocalFileStorageService qualify, which also rules out path traversal.
    [GeneratedRegex(@"^/uploads/(?<tenant>[0-9]{1,10})/(?<name>[0-9a-f]{32})(?<ext>\.(?:png|jpg|jpeg|webp|bmp))$", RegexOptions.CultureInvariant)]
    private static partial Regex UploadPath();

    // Decoding is memory heavy; excess requests wait briefly and then fall back to the original file.
    private const int MaxParallelResizes = 2;
    private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(10);

    private readonly string _uploadRoot;
    private readonly string _cacheRoot;
    private readonly int[] _widths;
    private readonly IImageProcessor _processor;
    private readonly ILogger<ImageVariantService> _logger;
    private readonly SemaphoreSlim _gate = new(MaxParallelResizes, MaxParallelResizes);
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new();

    public ImageVariantService(string webRootPath, string contentRootPath, MediaSettings settings,
        IImageProcessor processor, ILogger<ImageVariantService> logger)
    {
        _uploadRoot = Path.Combine(webRootPath, "uploads");
        _cacheRoot = Path.GetFullPath(Path.Combine(contentRootPath, settings.VariantCachePath));
        _widths = (settings.VariantWidths ?? MediaSettings.DefaultVariantWidths).Where(w => w > 0).Order().ToArray();
        _processor = processor;
        _logger = logger;
    }

    public async Task<string?> GetPathAsync(string uploadPath, int requestedWidth, CancellationToken ct = default)
    {
        Match match = UploadPath().Match(uploadPath);
        int width = requestedWidth > 0 ? _widths.FirstOrDefault(w => w >= requestedWidth) : 0;
        if (!match.Success || width == 0) return null;

        string tenant = match.Groups["tenant"].Value, name = match.Groups["name"].Value;
        // The original decides: once it is deleted, its variants are not served either.
        string source = Path.Combine(_uploadRoot, tenant, name + match.Groups["ext"].Value);
        if (!File.Exists(source)) return null;

        string target = Path.Combine(_cacheRoot, tenant, $"{name}-{width}.webp");
        var existing = new FileInfo(target);
        if (existing.Exists) return existing.Length > 0 ? target : null;

        // Not tied to one caller's token: other requests may be waiting for the same file.
        Lazy<Task<string?>> job = _inFlight.GetOrAdd(target,
            _ => new Lazy<Task<string?>>(() => CreateAsync(source, target, width)));
        try
        {
            return await job.Value.WaitAsync(ct);
        }
        finally
        {
            if (job.Value.IsCompleted) _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(target, job));
        }
    }

    public async Task CreateAllAsync(string uploadPath)
    {
        // One after the other, so a bulk upload leaves room for visitors' requests.
        foreach (int width in _widths) await GetPathAsync(uploadPath, width);
    }

    private async Task<string?> CreateAsync(string source, string target, int width)
    {
        if (!await _gate.WaitAsync(QueueTimeout)) return null;
        try
        {
            byte[]? resized = await Task.Run(() =>
            {
                using FileStream input = File.OpenRead(source);
                return _processor.ResizeToWebp(input, width);
            });
            // An empty file records "the original is the better choice", so it is not computed again.
            bool useful = resized is not null && resized.Length < new FileInfo(source).Length;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            string temporary = $"{target}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllBytesAsync(temporary, useful ? resized! : []);
            File.Move(temporary, target, overwrite: true);
            return useful ? target : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not create the {Width}px variant of {File}", width, Path.GetFileName(source));
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public int RemoveOrphans()
    {
        if (!Directory.Exists(_cacheRoot)) return 0;

        int removed = 0;
        foreach (string tenantFolder in Directory.EnumerateDirectories(_cacheRoot))
        {
            string originals = Path.Combine(_uploadRoot, Path.GetFileName(tenantFolder));
            HashSet<string> names = Directory.Exists(originals)
                ? Directory.EnumerateFiles(originals).Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet()
                : [];
            foreach (string variant in Directory.EnumerateFiles(tenantFolder, "*.webp"))
            {
                string name = Path.GetFileNameWithoutExtension(variant);
                if (names.Contains(name[..Math.Max(0, name.LastIndexOf('-'))])) continue;
                File.Delete(variant);
                removed++;
            }
        }
        return removed;
    }
}
