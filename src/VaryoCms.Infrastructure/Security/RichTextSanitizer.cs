using Ganss.Xss;
using VaryoCms.Application.Interfaces;

namespace VaryoCms.Infrastructure.Security;

/// <summary>
/// Allow-list based HTML cleaner for rich text written through the public API. Formatting, links, images and
/// tables are kept; scripts, event handlers, embeds, forms and page-level tags are dropped.
/// </summary>
public sealed class RichTextSanitizer : IRichTextSanitizer
{
    // The library allows these by default, but submitted text has no use for them and a form can be made to look
    // like part of the page it is shown on.
    private static readonly string[] BlockedTags =
        ["form", "input", "button", "textarea", "select", "option", "optgroup", "fieldset", "legend", "label", "datalist", "keygen", "output", "progress", "meter", "menuitem", "style"];

    private static readonly string[] ExtraTags = ["figure", "figcaption"];

    // "id" stays out and "name" is removed: either can shadow variables of the page the text is shown on.
    private static readonly string[] ExtraAttributes = ["class", "loading"];

    private static readonly string[] ExtraSchemes = ["mailto", "tel"];

    private readonly HtmlSanitizer _sanitizer = Create();   // configured once; Sanitize() is thread-safe

    public string Clean(string html) => html.Length == 0 ? html : _sanitizer.Sanitize(html);

    private static HtmlSanitizer Create()
    {
        var sanitizer = new HtmlSanitizer();
        foreach (string tag in BlockedTags) sanitizer.AllowedTags.Remove(tag);
        foreach (string tag in ExtraTags) sanitizer.AllowedTags.Add(tag);
        sanitizer.AllowedAttributes.Remove("name");
        foreach (string attribute in ExtraAttributes) sanitizer.AllowedAttributes.Add(attribute);
        foreach (string scheme in ExtraSchemes) sanitizer.AllowedSchemes.Add(scheme);
        sanitizer.AllowedCssProperties.Remove("position");   // no overlays on top of the page
        return sanitizer;
    }
}
