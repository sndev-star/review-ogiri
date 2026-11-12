using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Sharing;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

[Collection("Topic database")]
public class PageMetadataTests
{
    [Theory]
    [InlineData("/", false, true, "参考になった？｜レビューされないものを、レビューするサイト")]
    [InlineData("/topics?page=2&sort=reviews-desc", false, true, "参考になった？｜レビューされないものを、レビューするサイト")]
    [InlineData("/terms", false, true, "利用規約｜参考になった？")]
    [InlineData("/privacy", false, true, "プライバシーポリシー｜参考になった？")]
    [InlineData("/login?returnTo=secret", true, true, "ログイン｜参考になった？")]
    [InlineData("/register", true, true, "新規登録｜参考になった？")]
    [InlineData("/confirm-email?token=secret&email=private", true, false, "メールアドレスの確認｜参考になった？")]
    [InlineData("/verify-email", true, false, "メールアドレスの確認｜参考になった？")]
    [InlineData("/forgot-password", true, false, "パスワードの再設定｜参考になった？")]
    [InlineData("/reset-password?token=secret", true, false, "パスワードの再設定｜参考になった？")]
    [InlineData("/topics/1/reviews/new", true, false, "レビューを投稿｜参考になった？")]
    [InlineData("/reviews/1/edit", true, false, "レビューを編集｜参考になった？")]
    [InlineData("/mypage", true, false, "マイページ｜参考になった？")]
    [InlineData("/mypage/profile/edit", true, false, "プロフィール編集｜参考になった？")]
    [InlineData("/mypage/account", true, false, "アカウント設定｜参考になった？")]
    [InlineData("/mypage/account/password", true, false, "パスワード変更｜参考になった？")]
    [InlineData("/admin/topics", true, false, "お題管理｜参考になった？")]
    [InlineData("/admin/topics/new", true, false, "お題を新規登録｜参考になった？")]
    [InlineData("/admin/topics/1/edit", true, false, "お題を編集｜参考になった？")]
    [InlineData("/admin/reviews", true, false, "非公開レビュー管理｜参考になった？")]
    [InlineData("/admin/reviews/1", true, false, "非公開レビュー詳細｜参考になった？")]
    [InlineData("/admin/unconfirmed-accounts", true, false, "未確認アカウントの整理｜参考になった？")]
    [InlineData("/index.html", false, true, "参考になった？｜レビューされないものを、レビューするサイト")]
    public async Task InitialHtml_ContainsMetadataWithoutSecrets(string path, bool noIndex, bool ogp, string title)
    {
        await using var app = CreateApp(false);
        using var client = app.CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains($"<title>{HtmlEncoder.Default.Encode(title)}</title>", html);
        Assert.Equal(noIndex, html.Contains("name=\"robots\" content=\"noindex\""));
        Assert.Equal(ogp, html.Contains("property=\"og:title\""));
        Assert.DoesNotContain("secret", html);
        Assert.DoesNotContain("private", html);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        if (ogp)
        {
            Assert.Contains("content=\"website\"", html);
            Assert.Contains("content=\"summary_large_image\"", html);
            Assert.Contains("https://share.example/ogp.png", html);
            Assert.Contains("property=\"og:image:width\" content=\"1200\"", html);
            Assert.DoesNotContain("?page", html);
        }
        if (path.StartsWith("/topics?") || path is "/topics" or "/" or "/index.html")
        {
            Assert.Contains(HtmlEncoder.Default.Encode(PageMetadataService.SiteDescription), html);
            Assert.Contains("property=\"og:url\" content=\"https://share.example/topics\"", html);
        }
    }

    [Fact]
    public async Task ProductionHtml_UsesConfiguredOriginEvenWithUntrustedHost()
    {
        await using var app = CreateApp(false, true);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Host = "untrusted.example";
        var html = await client.GetStringAsync("/topics");
        Assert.Contains("https://share.example/topics", html);
        Assert.DoesNotContain("untrusted.example", html);
        using var image = await client.GetAsync("/ogp.png");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IConfiguration>()["Site:PublicOrigin"] = "http://untrusted.example/path";
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<PageMetadataService>().GetAsync("/topics", CancellationToken.None));
    }

    [Fact]
    public async Task StaticFilesAndUnknownRoutes_AreNotReplacedBySuccessfulHtml()
    {
        await using var app = CreateApp(false);
        using var client = app.CreateClient();
        using var image = await client.GetAsync("/ogp.png");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.True((await image.Content.ReadAsByteArrayAsync()).Length > 1000);
        foreach (var path in new[] { "/api/unknown", "/assets/missing.js", "/unknown" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        using var badPath = await client.GetAsync("/api/page-metadata?path=https%3A%2F%2Fevil.example");
        Assert.Equal(HttpStatusCode.NotFound, badPath.StatusCode);
    }

    [Fact]
    public async Task DynamicMetadata_RespectsPublicationDeletionAndEscaping()
    {
        await using var app = CreateApp(true);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var author = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = Guid.NewGuid().ToString(), DisplayName = "名前\"><script>alert(1)</script>", Biography = "非公開扱いの自己紹介" };
        var topic = new Topic { IsPublished = true, Name = "OGP-" + Guid.NewGuid().ToString("N"), ImageBlobName = "available.png" };
        var review = new Review { Author = author, Topic = topic, Rating = 1, Title = "タイトル\"><script>alert(2)</script>", Body = "改行\nを 空白に " + string.Concat(Enumerable.Repeat("😀", 110)) };
        db.Add(review);
        await db.SaveChangesAsync();
        try
        {
            using var client = app.CreateClient();
            async Task<PageMetadata> Get(string path) => (await client.GetFromJsonAsync<PageMetadata>("/api/page-metadata?path=" + Uri.EscapeDataString(path)))!;
            var data = await Get($"/reviews/{review.Id}");
            Assert.StartsWith(review.Title, data.Title);
            Assert.StartsWith(author.DisplayName + "さんの評価：★1／5。改行 を 空白に ", data.Description);
            Assert.EndsWith("…", data.Description);
            Assert.Equal(101, new System.Globalization.StringInfo(data.Description.Split('。', 2)[1]).LengthInTextElements);
            Assert.Equal(1600, data.Image.Width);
            Assert.Equal(900, data.Image.Height);
            Assert.Equal($"https://share.example/api/topics/{topic.Id}/image", data.Image.Url);
            var html = await client.GetStringAsync($"/reviews/{review.Id}?page=2");
            Assert.DoesNotContain("<script>alert", html);
            Assert.Contains(HtmlEncoder.Default.Encode(review.Title), html);
            var profile = await Get("/users/" + author.Id);
            Assert.DoesNotContain(author.Biography, profile.Description);

            topic.ImageBlobName = "missing.png";
            await db.SaveChangesAsync();
            Assert.EndsWith("/ogp.png", (await Get($"/topics/{topic.Id}")).Image.Url);
            author.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            Assert.StartsWith("退会済みユーザーさん", (await Get($"/reviews/{review.Id}")).Description);
            Assert.Equal("退会済みユーザー｜参考になった？", (await Get("/users/" + author.Id)).Title);

            review.HiddenAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await AssertHidden(client, $"/reviews/{review.Id}", review.Title);
            review.HiddenAt = null;
            topic.IsPublished = false;
            await db.SaveChangesAsync();
            await AssertHidden(client, $"/reviews/{review.Id}", review.Title);
            await AssertHidden(client, $"/topics/{topic.Id}", topic.Name);
            topic.IsPublished = true;
            topic.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await AssertHidden(client, $"/reviews/{review.Id}", review.Title);
            await AssertHidden(client, $"/topics/{topic.Id}", topic.Name);
            using var hiddenImage = await client.GetAsync($"/api/topics/{topic.Id}/image");
            Assert.Equal(HttpStatusCode.NotFound, hiddenImage.StatusCode);
        }
        finally
        {
            // 接続先を検証したテストDBから、このケースが追加した行だけを削除する。
            await db.Reviews.IgnoreQueryFilters().Where(r => r.Id == review.Id).ExecuteDeleteAsync();
            await db.Topics.IgnoreQueryFilters().Where(t => t.Id == topic.Id).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Id == author.Id).ExecuteDeleteAsync();
        }
    }

    private static async Task AssertHidden(HttpClient client, string path, string secret)
    {
        foreach (var url in new[] { path, "/api/page-metadata?path=" + Uri.EscapeDataString(path) })
        {
            using var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain(secret, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        }
    }

    private static WebApplicationFactory<Program> CreateApp(bool database, bool production = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(production ? "Production" : "Development");
            if (production) builder.UseWebRoot(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../frontend/dist")));
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var settings = new Dictionary<string, string?> { ["Site:PublicOrigin"] = "https://share.example" };
                if (database)
                {
                    var connectionString = configuration.Build().GetConnectionString("TestConnection") ?? throw new InvalidOperationException("TestConnection is required.");
                    var connection = new NpgsqlConnectionStringBuilder(connectionString);
                    if (connection.Host != "127.0.0.1" || connection.Port != 5434 || connection.Database != "review_ogiri_test")
                        throw new InvalidOperationException("Refusing to modify a non-test database.");
                    settings["ConnectionStrings:DefaultConnection"] = connectionString;
                }
                configuration.AddInMemoryCollection(settings);
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITopicImageStore>();
                services.AddSingleton<ITopicImageStore>(new FakeImages());
            });
        });

    private sealed class FakeImages : ITopicImageStore
    {
        public Task<string> UploadAsync(Stream image, string contentType, string extension, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string blobName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken) => Task.FromResult<Stream?>(blobName == "available.png"
            ? new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 6, 64, 0, 0, 3, 132]) : null);
    }
}
