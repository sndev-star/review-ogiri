namespace ReviewOgiri.Api.Sharing;

public static class SiteEndpoints
{
    /// <summary>初回HTMLを返す画面ルートを登録する。未定義のAPIと静的ファイルはHTMLで隠さない。</summary>
    public static void MapSitePages(this WebApplication app)
    {
        app.MapGet("/index.html", RenderAsync);
        app.MapFallback(RenderAsync);
    }

    private static async Task RenderAsync(HttpContext context, PageMetadataService metadata, SiteHtmlService html)
    {
        if (context.Request.Path.StartsWithSegments("/api") || !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        var path = context.Request.Path == "/index.html" ? "/" : context.Request.Path.Value ?? "/";
        var result = await metadata.GetAsync(path, context.RequestAborted);
        var content = await html.RenderAsync(result, context.RequestAborted);
        if (content is null)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync("画面のビルド成果物がありません。frontendのビルドを実行してください。", context.RequestAborted);
            return;
        }
        context.Response.StatusCode = result.StatusCode;
        context.Response.ContentType = "text/html; charset=utf-8";
        if (!HttpMethods.IsHead(context.Request.Method)) await context.Response.WriteAsync(content, context.RequestAborted);
    }
}
