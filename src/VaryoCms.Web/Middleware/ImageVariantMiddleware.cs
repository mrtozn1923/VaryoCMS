using VaryoCms.Application.Interfaces;

namespace VaryoCms.Web.Middleware;

// Serves "/uploads/{tenant}/{file}?w=N" as a smaller WebP image. Everything else, including browsers without
// WebP support, falls through to the static file middleware and gets the original.
public sealed class ImageVariantMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IImageVariantService _variants;

    public ImageVariantMiddleware(RequestDelegate next, IImageVariantService variants)
    {
        _next = next;
        _variants = variants;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        HttpRequest request = context.Request;
        if (!(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            || !request.Path.StartsWithSegments("/uploads")
            || !int.TryParse(request.Query["w"], out int width))
        {
            await _next(context);
            return;
        }

        // The same address answers with WebP or the original depending on this header.
        context.Response.Headers.Vary = "Accept";
        string? file = request.Headers.Accept.ToString().Contains("image/webp", StringComparison.OrdinalIgnoreCase)
            ? await _variants.GetPathAsync(request.Path.Value!, width, context.RequestAborted)
            : null;
        if (file is null)
        {
            await _next(context);
            return;
        }

        context.Response.ContentType = "image/webp";
        context.Response.ContentLength = new FileInfo(file).Length;
        ApplyUploadHeaders(context.Response);
        if (HttpMethods.IsGet(request.Method)) await context.Response.SendFileAsync(file, context.RequestAborted);
    }

    // Shared with the static file middleware: uploads never run as active content and never change.
    public static void ApplyUploadHeaders(HttpResponse response)
    {
        response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        response.Headers.XContentTypeOptions = "nosniff";
        // Stored names are unique and never reused (cropping writes a new file), so clients may keep them.
        response.Headers.CacheControl = "public, max-age=31536000, immutable";
    }
}
