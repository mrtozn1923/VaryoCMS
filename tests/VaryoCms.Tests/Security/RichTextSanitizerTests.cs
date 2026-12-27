using VaryoCms.Infrastructure.Security;

namespace VaryoCms.Tests.Security;

public class RichTextSanitizerTests
{
    private readonly RichTextSanitizer _sut = new();

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<img src=x onerror=\"alert(1)\">")]
    [InlineData("<svg onload=\"alert(1)\"></svg>")]
    [InlineData("<svg><animate onbegin=\"alert(1)\" attributeName=x dur=1s></svg>")]
    [InlineData("<iframe srcdoc=\"<script>alert(1)</script>\"></iframe>")]
    [InlineData("<iframe src=\"javascript:alert(1)\"></iframe>")]
    [InlineData("</textarea><script>alert(1)</script>")]
    [InlineData("<details open ontoggle=\"alert(1)\">x</details>")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>")]
    [InlineData("<a href=\" jav&#x09;ascript:alert(1)\">x</a>")]
    [InlineData("<object data=\"data:text/html,<script>alert(1)</script>\"></object>")]
    [InlineData("<embed src=\"javascript:alert(1)\">")]
    [InlineData("<math><mtext><table><mglyph><style><!--</style><img title=\"--&gt;&lt;img src=1 onerror=alert(1)&gt;\">")]
    [InlineData("<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\">")]
    [InlineData("<p style=\"background:url(javascript:alert(1))\">x</p>")]
    public void Active_content_is_removed(string html)
    {
        string clean = _sut.Clean(html);

        Assert.DoesNotContain("<script", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<object", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<embed", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<svg", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"<[^>]*\son\w+\s*=", clean);
    }

    [Theory]
    [InlineData("<form action=\"https://evil.example/\"><input name=\"p\"><button>Save</button></form>")]
    [InlineData("<textarea name=\"p\">x</textarea><select name=\"s\"><option>1</option></select>")]
    [InlineData("<link rel=\"stylesheet\" href=\"https://evil.example/a.css\"><meta http-equiv=\"refresh\" content=\"0\">")]
    [InlineData("<style>body{display:none}</style><base href=\"https://evil.example/\">")]
    public void Forms_and_page_level_tags_are_removed(string html)
        => Assert.DoesNotMatch("<(form|input|button|textarea|select|option|link|meta|style|base)\\b", _sut.Clean(html));

    [Fact]
    public void Page_shadowing_and_overlay_tricks_are_removed()
    {
        string clean = _sut.Clean("<a id=\"config\" name=\"config\" href=\"/x\">a</a><div style=\"position:fixed;color:red\">b</div>");

        Assert.DoesNotMatch("id=|name=|position", clean);
        Assert.Contains("href=\"/x\"", clean);
        Assert.Contains("color", clean);
    }

    [Theory]
    [InlineData("<h2>Title</h2><p>Text with <strong>bold</strong> and <em>italic</em>.</p>")]
    [InlineData("<ul><li>One</li><li>Two</li></ul>")]
    [InlineData("<pre class=\"language-csharp\"><code>if (a &lt; b &amp;&amp; c &gt; d) { }</code></pre>")]
    [InlineData("<table><thead><tr><th>A</th></tr></thead><tbody><tr><td colspan=\"2\">B</td></tr></tbody></table>")]
    [InlineData("<a href=\"https://example.com/a?b=1\" target=\"_blank\" rel=\"noopener\">link</a>")]
    [InlineData("<a href=\"mailto:a@example.com\">mail</a><a href=\"tel:+901112233\">phone</a><a href=\"/about\">about</a>")]
    [InlineData("<figure><img src=\"/uploads/a.png\" alt=\"A\" width=\"800\" height=\"450\" loading=\"lazy\"><figcaption>A</figcaption></figure>")]
    public void Ordinary_formatting_is_unchanged(string html) => Assert.Equal(html, _sut.Clean(html));

    [Fact]
    public void Plain_text_stays_readable()
        => Assert.Equal("Price &lt; 5 &amp; size &gt; 3\nşğüöçı", _sut.Clean("Price < 5 & size > 3\nşğüöçı"));

    [Fact]
    public void Empty_text_stays_empty() => Assert.Equal("", _sut.Clean(""));
}
