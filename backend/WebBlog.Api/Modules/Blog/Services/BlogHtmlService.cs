using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Lọc HTML đầu vào theo allowlist chặt chẽ (B4) và trích văn bản thuần giữ khoảng cách giữa khối
/// để chuẩn hóa tìm kiếm bằng <see cref="SearchKey.From"/>.
/// </summary>
public sealed partial class BlogHtmlService
{
    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "h2", "h3", "h4", "ul", "ol", "li",
        "strong", "b", "em", "i", "blockquote", "pre", "code",
        "table", "thead", "tbody", "tfoot", "tr", "th", "td",
        "a", "img"
    };

    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "h1", "h2", "h3", "h4", "h5", "h6",
        "ul", "ol", "li", "blockquote", "pre", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "div"
    };

    [GeneratedRegex(@"^language-[a-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageClassRegex();

    [GeneratedRegex(@"^/api/media/images/[a-f0-9]{32}\.(jpg|png|webp)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LocalMediaPathRegex();

    [GeneratedRegex(@"^https?://[^/\s]+(/api/media/images/[a-f0-9]{32}\.(jpg|png|webp))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteLocalMediaRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    private readonly HtmlSanitizer sanitizer = CreateSanitizer();

    private static HtmlSanitizer CreateSanitizer()
    {
        var s = new HtmlSanitizer();
        s.AllowedTags.Clear();
        foreach (var tag in AllowedTags) s.AllowedTags.Add(tag);

        s.AllowedAttributes.Clear();
        foreach (var attr in new[] { "href", "target", "rel", "src", "alt", "title", "width", "height", "class", "colspan", "rowspan", "scope" })
            s.AllowedAttributes.Add(attr);

        s.AllowedSchemes.Clear();
        s.AllowedSchemes.Add("http");
        s.AllowedSchemes.Add("https");

        s.AllowedCssProperties.Clear();
        s.AllowedAtRules.Clear();
        s.AllowDataAttributes = false;
        s.KeepChildNodes = true;

        s.RemovingTag += (_, args) =>
        {
            if (args.Tag.TagName.ToLowerInvariant() is "script" or "style" or "iframe" or "object" or "embed" or "noscript" or "template" or "svg" or "math")
                args.Tag.InnerHtml = "";
        };

        s.FilterUrl += (_, args) =>
        {
            // Giữ URL tương đối /api/media/images/... cho img src (HtmlSanitizer chỉ mở http/https theo mặc định).
            if (args.OriginalUrl is not null && LocalMediaPathRegex().IsMatch(args.OriginalUrl.Trim()))
                args.SanitizedUrl = args.OriginalUrl.Trim();
        };

        return s;
    }

    public string Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var firstPass = sanitizer.Sanitize(html);
        var parser = new HtmlParser();
        using var document = parser.ParseDocument($"<body>{firstPass}</body>");
        var body = document.Body!;
        CleanSubtree(body);
        return body.InnerHtml.Trim();
    }

    public string ExtractPlainText(string? sanitizedHtml) => ExtractPlainTextStatic(sanitizedHtml);

    public static string ExtractPlainTextStatic(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var parser = new HtmlParser();
        using var document = parser.ParseDocument($"<body>{html}</body>");
        var sb = new StringBuilder();
        AppendText(document.Body!, sb);
        return WhitespaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    public static string? NormalizeThumbnailUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (trimmed.Length > 500) return null;
        return NormalizeImageSrc(trimmed);
    }

    private static void CleanSubtree(IElement root)
    {
        foreach (var element in root.QuerySelectorAll("*").ToList())
        {
            var tag = element.TagName.ToLowerInvariant();
            if (!AllowedTags.Contains(tag))
            {
                element.Remove();
                continue;
            }

            if (tag == "a") CleanAnchor(element);
            else if (tag == "img") CleanImage(element);
            else if (tag is "pre" or "code") CleanCodeElement(element);
            else if (tag is "th" or "td") CleanTableCell(element);
            else StripAllAttributes(element);
        }
    }

    private static void CleanAnchor(IElement el)
    {
        var href = el.GetAttribute("href")?.Trim();
        var title = el.GetAttribute("title")?.Trim();
        var target = el.GetAttribute("target")?.Trim();
        StripAllAttributes(el);

        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            // Giữ text nhưng bỏ liên kết không hợp lệ.
            return;
        }

        el.SetAttribute("href", uri.AbsoluteUri);
        if (!string.IsNullOrEmpty(title)) el.SetAttribute("title", title);
        if (target == "_blank")
        {
            el.SetAttribute("target", "_blank");
            el.SetAttribute("rel", "noopener noreferrer");
        }
    }

    private static void CleanImage(IElement el)
    {
        var rawSrc = el.GetAttribute("src")?.Trim();
        var alt = el.GetAttribute("alt")?.Trim();
        var title = el.GetAttribute("title")?.Trim();
        var width = ParsePositiveIntAttr(el.GetAttribute("width"), 1, 4096);
        var height = ParsePositiveIntAttr(el.GetAttribute("height"), 1, 4096);
        StripAllAttributes(el);

        var normalized = NormalizeImageSrc(rawSrc);
        if (normalized is null)
        {
            el.Remove();
            return;
        }

        el.SetAttribute("src", normalized);
        if (alt is not null) el.SetAttribute("alt", alt);
        if (!string.IsNullOrEmpty(title)) el.SetAttribute("title", title);
        if (width.HasValue) el.SetAttribute("width", width.Value.ToString(CultureInfo.InvariantCulture));
        if (height.HasValue) el.SetAttribute("height", height.Value.ToString(CultureInfo.InvariantCulture));
    }

    private static void CleanCodeElement(IElement el)
    {
        var rawClass = el.GetAttribute("class");
        StripAllAttributes(el);
        if (string.IsNullOrWhiteSpace(rawClass)) return;
        var allowed = rawClass.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToLowerInvariant())
            .Where(c => LanguageClassRegex().IsMatch(c))
            .Distinct()
            .Take(2)
            .ToArray();
        if (allowed.Length > 0) el.SetAttribute("class", string.Join(' ', allowed));
    }

    private static void CleanTableCell(IElement el)
    {
        var colspan = ParsePositiveIntAttr(el.GetAttribute("colspan"), 1, 50);
        var rowspan = ParsePositiveIntAttr(el.GetAttribute("rowspan"), 1, 50);
        var scope = el.GetAttribute("scope")?.Trim().ToLowerInvariant();
        StripAllAttributes(el);

        if (colspan is > 1) el.SetAttribute("colspan", colspan.Value.ToString(CultureInfo.InvariantCulture));
        if (rowspan is > 1) el.SetAttribute("rowspan", rowspan.Value.ToString(CultureInfo.InvariantCulture));
        if (el.TagName.Equals("th", StringComparison.OrdinalIgnoreCase) && scope is "col" or "row" or "colgroup" or "rowgroup")
            el.SetAttribute("scope", scope);
    }

    private static void StripAllAttributes(IElement el)
    {
        foreach (var attr in el.Attributes.Select(a => a.Name).ToArray())
            el.RemoveAttribute(attr);
    }

    private static int? ParsePositiveIntAttr(string? raw, int min, int max) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n
            : null;

    internal static string? NormalizeImageSrc(string? rawSrc)
    {
        if (string.IsNullOrWhiteSpace(rawSrc)) return null;
        var trimmed = rawSrc.Trim();
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase))
            return null;

        // Chuẩn hóa URL tuyệt đối cùng host trỏ tới /api/media/images/... thành đường dẫn tương đối.
        var absLocal = AbsoluteLocalMediaRegex().Match(trimmed);
        if (absLocal.Success) return absLocal.Groups[1].Value;

        if (LocalMediaPathRegex().IsMatch(trimmed)) return trimmed;

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            if (uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return null;
            if (uri.AbsolutePath.StartsWith("/api/media/images/", StringComparison.OrdinalIgnoreCase))
                return LocalMediaPathRegex().IsMatch(uri.AbsolutePath) ? uri.AbsolutePath : null;
            return uri.AbsoluteUri;
        }

        return null;
    }

    private static void AppendText(INode node, StringBuilder sb)
    {
        if (node is IText text)
        {
            sb.Append(text.Data);
            return;
        }

        if (node is IElement element && BlockElements.Contains(element.TagName))
        {
            sb.Append(' ');
            foreach (var child in node.ChildNodes) AppendText(child, sb);
            sb.Append(' ');
            return;
        }

        foreach (var child in node.ChildNodes) AppendText(child, sb);
    }
}
