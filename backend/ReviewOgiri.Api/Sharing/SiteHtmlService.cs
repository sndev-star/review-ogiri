namespace ReviewOgiri.Api.Sharing;

/// <summary>ViteでビルドしたHTMLを読み込み、head内の専用領域だけを差し替える。</summary>
public sealed class SiteHtmlService(IWebHostEnvironment environment)
{
    public const string StartMarker = "<!--page-metadata:start-->";
    public const string EndMarker = "<!--page-metadata:end-->";
    public string RootPath { get; } = environment.IsDevelopment()
        ? Path.GetFullPath(Path.Combine(environment.ContentRootPath, "../../frontend/dist"))
        : environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");

    /// <summary>ビルド済みHTMLに安全なメタ情報を埋め込む。成果物がなければnull、専用領域が欠ける場合は例外。</summary>
    public async Task<string?> RenderAsync(PageMetadata metadata, CancellationToken cancellationToken)
    {
        var path = Path.Combine(RootPath, "index.html");
        if (!File.Exists(path)) return null;
        var template = await File.ReadAllTextAsync(path, cancellationToken);
        var start = template.IndexOf(StartMarker, StringComparison.Ordinal);
        var end = template.IndexOf(EndMarker, StringComparison.Ordinal);
        if (start < 0 || end < start) throw new InvalidOperationException("HTMLのメタ情報挿入領域が見つかりません。");
        return template[..(start + StartMarker.Length)] + "\n" + metadata.ToHeadHtml() + template[end..];
    }
}
