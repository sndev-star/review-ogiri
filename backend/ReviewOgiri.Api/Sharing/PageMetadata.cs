using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;

namespace ReviewOgiri.Api.Sharing;

public sealed record ShareImage(string Url, string Alt, string Type, int Width, int Height);
public sealed record PageMetadata(string Title, string Description, string Url, ShareImage Image,
    bool NoIndex = false, bool IncludeOgp = true, [property: JsonIgnore] int StatusCode = 200)
{
    /// <summary>DB由来の文字列を属性値・本文ともにエスケープしてhead用HTMLにする。</summary>
    public string ToHeadHtml()
    {
        var html = new StringBuilder($"<title>{HtmlEncoder.Default.Encode(Title)}</title>\n");
        void Meta(string attribute, string key, string value) => html.AppendLine(
            $"<meta {attribute}=\"{key}\" content=\"{HtmlEncoder.Default.Encode(value)}\" data-page-metadata />");
        Meta("name", "description", Description);
        if (NoIndex) Meta("name", "robots", "noindex");
        if (!IncludeOgp) return html.ToString();
        Meta("property", "og:site_name", "参考になった？");
        Meta("property", "og:locale", "ja_JP");
        Meta("property", "og:type", "website");
        Meta("property", "og:title", Title);
        Meta("property", "og:description", Description);
        Meta("property", "og:url", Url);
        Meta("property", "og:image", Image.Url);
        Meta("property", "og:image:alt", Image.Alt);
        Meta("property", "og:image:type", Image.Type);
        Meta("property", "og:image:width", Image.Width.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Meta("property", "og:image:height", Image.Height.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Meta("name", "twitter:card", "summary_large_image");
        Meta("name", "twitter:title", Title);
        Meta("name", "twitter:description", Description);
        Meta("name", "twitter:image", Image.Url);
        Meta("name", "twitter:image:alt", Image.Alt);
        return html.ToString();
    }
}
