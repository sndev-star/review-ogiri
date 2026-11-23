using System.Globalization;
using System.Text.RegularExpressions;
using Azure;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Sharing;

/// <summary>認証状態に依存せず、公開可能な情報だけから共有用DTOを生成する。</summary>
public sealed class PageMetadataService(ReviewOgiriDbContext db, ITopicImageStore images,
    IConfiguration configuration, IWebHostEnvironment environment, ILogger<PageMetadataService> logger)
{
    public const string SiteTitle = "参考になった？｜レビューされないものを、レビューするサイト";
    public const string SiteDescription = "月曜日、二度寝、6月。普通はレビューしないものに、レビューしてみる。そんな大喜利サイトです。";

    /// <summary>クエリを含まない画面パスからメタ情報を生成する。未存在・非公開は情報を含まない404相当のDTOを返す。</summary>
    /// <param name="path">アプリ内の絶対パス。URLやクエリ文字列は受け付けない。</param>
    /// <param name="cancellationToken">DB・画像読み取りを中断するトークン。</param>
    /// <returns>初回HTMLと画面遷移で共用するメタ情報。不正なパスは404相当。</returns>
    public async Task<PageMetadata> GetAsync(string path, CancellationToken cancellationToken)
    {
        var origin = configuration["Site:PublicOrigin"];
        if (string.IsNullOrWhiteSpace(origin) && environment.IsDevelopment()) origin = "http://localhost:5275";
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && !(environment.IsDevelopment() && uri.Scheme == "http" && uri.IsLoopback)) ||
            uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
            throw new InvalidOperationException("Site:PublicOriginに本番のHTTPSオリジンを設定してください。");
        origin = uri.GetLeftPart(UriPartial.Authority);
        var common = new ShareImage(origin + "/ogp.png", "参考になった？ — レビューされないものを、レビューするサイト", "image/png", 1200, 630);
        PageMetadata Page(string title, string description, string urlPath, bool noIndex = false, bool ogp = true) =>
            new(title, description, origin + urlPath, common, noIndex, ogp);
        PageMetadata Missing() => Page("ページが見つかりません｜参考になった？", "ページが見つかりません。", "/topics", true, false) with { StatusCode = 404 };
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.StartsWith("//") || path.IndexOfAny(['?', '#', '\\']) >= 0) return Missing();
        path = path == "/" ? path : path.TrimEnd('/');
        if (path is "/" or "/reviews") return Page("レビュー一覧｜参考になった？", SiteDescription, "/reviews");
        if (path == "/topics") return Page(SiteTitle, SiteDescription, "/topics");
        if (path == "/terms") return Page("利用規約｜参考になった？", "「参考になった？」の利用規約です。サービスの利用条件や投稿に関するルールをご案内します。", path);
        if (path == "/privacy") return Page("プライバシーポリシー｜参考になった？", "「参考になった？」における個人情報の取り扱いについてご案内します。", path);
        if (path == "/login") return Page("ログイン｜参考になった？", "『参考になった？』にログインして、投稿したレビューの管理や『参考になった』の投票を楽しもう。", path, true);
        if (path == "/register") return Page("新規登録｜参考になった？", "無料で登録して、投稿したレビューの管理や「参考になった」の投票を楽しもう。", path, true);

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var operation = path switch
        {
            "/verify-email" or "/confirm-email" => "メールアドレスの確認",
            "/forgot-password" or "/reset-password" => "パスワードの再設定",
            "/mypage" => "マイページ",
            "/mypage/profile/edit" => "プロフィール編集",
            "/mypage/account" => "アカウント設定",
            "/mypage/account/password" => "パスワード変更",
            "/admin/topics" => "お題管理",
            "/admin/topics/new" => "お題を新規登録",
            "/admin/reviews" => "非公開レビュー管理",
            "/admin/unconfirmed-accounts" => "未確認アカウントの整理",
            _ => null
        };
        if (parts.Length == 4 && parts[0] == "topics" && IsId(parts[1]) && parts[2] == "reviews" && parts[3] == "new") operation = "レビューを投稿";
        if (parts.Length == 3 && parts[0] == "reviews" && IsId(parts[1]) && parts[2] == "edit") operation = "レビューを編集";
        if (parts.Length == 4 && parts[0] == "admin" && parts[1] == "topics" && IsId(parts[2]) && parts[3] == "edit") operation = "お題を編集";
        if (parts.Length == 3 && parts[0] == "admin" && parts[1] == "reviews" && IsId(parts[2])) operation = "非公開レビュー詳細";
        if (operation is not null) return Page(operation + "｜参考になった？", operation + "の画面です。", path, true, false);

        // IgnoreQueryFiltersは使用しない。管理者のCookieでも公開対象を広げない。
        if (parts.Length == 2 && parts[0] == "topics" && IsId(parts[1]))
        {
            var topic = await db.Topics.AsNoTracking().SingleOrDefaultAsync(t => t.Id == int.Parse(parts[1], CultureInfo.InvariantCulture), cancellationToken);
            if (topic is null) return Missing();
            return Page(topic.Name + "のレビュー｜参考になった？", $"「{topic.Name}」って、実際どう？ みんなの星評価とレビューを読んで、あなたの感想も投稿してみよう。", $"/topics/{topic.Id}")
                with { Image = await TopicImageAsync(origin, topic.Id, topic.Name, topic.ImageBlobName, common, cancellationToken) };
        }
        if (parts.Length == 2 && parts[0] == "reviews" && IsId(parts[1]))
        {
            var review = await db.Reviews.AsNoTracking().Include(r => r.Topic).Include(r => r.Author)
                .SingleOrDefaultAsync(r => r.Id == int.Parse(parts[1], CultureInfo.InvariantCulture), cancellationToken);
            if (review is null) return Missing();
            var author = review.Author is null ? "ゲスト" : review.Author.DeletedAt is null ? review.Author.DisplayName : "退会済みユーザー";
            var body = Regex.Replace(review.Body, @"\s+", " ").Trim();
            // 絵文字や結合文字の途中で切らないよう、表示上の文字単位で100文字までにする。
            var text = new StringInfo(body);
            var excerpt = text.LengthInTextElements > 100 ? text.SubstringByTextElements(0, 100) + "…" : body;
            return Page($"{review.Title}｜{review.Topic.Name}のレビュー｜参考になった？", $"{author}さんの評価：★{review.Rating}／5。{excerpt}", $"/reviews/{review.Id}")
                with { Image = await TopicImageAsync(origin, review.TopicId, review.Topic.Name, review.Topic.ImageBlobName, common, cancellationToken) };
        }
        if (parts.Length == 2 && parts[0] == "users")
        {
            var user = await db.Users.AsNoTracking().Where(u => u.Id == parts[1])
                .Select(u => new { u.DisplayName, u.DeletedAt }).SingleOrDefaultAsync(cancellationToken);
            if (user is null) return Missing();
            if (user.DeletedAt is not null) return Page("退会済みユーザー｜参考になった？", "このユーザーは退会済みです。", path);
            return Page($"{user.DisplayName}さんのレビュー｜参考になった？", $"{user.DisplayName}さんが投稿したレビューの一覧です。ふだんはレビューしないものへの、星評価と感想を読んでみよう。", "/users/" + Uri.EscapeDataString(parts[1]));
        }
        return Missing();
    }

    private static bool IsId(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;

    private async Task<ShareImage> TopicImageAsync(string origin, int id, string name, string blobName,
        ShareImage common, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await images.OpenReadAsync(blobName, cancellationToken);
            if (stream is null) return common;
            // 保存時の上限に揃え、寸法不明・壊れた画像では共通画像に戻す。
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + count > 5_000_000) return common;
                buffer.Write(chunk, 0, count);
            }
            var dimensions = ImageDimensions.Read(buffer.ToArray());
            return dimensions is { } d ? new ShareImage($"{origin}/api/topics/{id}/image", name + "のお題画像", d.Type, d.Width, d.Height) : common;
        }
        catch (Exception ex) when (ex is RequestFailedException or IOException or HttpRequestException)
        {
            logger.LogWarning("OGP用のお題画像を取得できなかったため、共通画像を使用します。TopicId: {TopicId}", id);
            return common;
        }
    }
}
