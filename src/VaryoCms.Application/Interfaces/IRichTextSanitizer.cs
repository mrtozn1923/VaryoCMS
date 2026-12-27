namespace VaryoCms.Application.Interfaces;

/// <summary>Removes active content (scripts, event handlers, embeds, forms) from HTML that came from outside.</summary>
public interface IRichTextSanitizer
{
    string Clean(string html);
}
