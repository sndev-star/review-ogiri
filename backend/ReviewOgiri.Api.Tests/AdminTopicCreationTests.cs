using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

[Collection("Topic database")]
public class AdminTopicCreationTests
{
    private const string Endpoint = "/api/admin/topics";
    private static readonly byte[] PngImage = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9fz6cAAAAASUVORK5CYII=");

    [Fact(DisplayName = "お題登録APIは未ログインと一般ユーザーを拒否する")]
    public async Task CreateTopic_RejectsAnonymousAndNonAdmin()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();

        using var anonymous = await PostAsync(client, "権限テスト", role: null);
        using var member = await PostAsync(client, "権限テスト", role: "Member");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, member.StatusCode);
        Assert.Equal(0, images.UploadCount);
    }

    [Fact(DisplayName = "お題登録APIは偽装送信対策トークンのない投稿を拒否する")]
    public async Task CreateTopic_RejectsMissingCsrfToken()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();

        using var response = await PostAsync(client, "トークンなし", "Admin", includeCsrf: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, images.UploadCount);
    }

    [Fact(DisplayName = "お題登録APIは不正な入力を画像保存前に拒否する")]
    public async Task CreateTopic_RejectsInvalidInputBeforeUploading()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();

        // 入力不備でBlob保存へ進まないことを、画像保存回数でも確認する。
        using var blankName = await PostAsync(client, "   ", "Admin");
        using var longName = await PostAsync(client, new string('あ', 51), "Admin");
        using var tooManyTags = await PostAsync(client, "タグ過多", "Admin", tags: ["1", "2", "3", "4", "5", "6"]);
        using var longTag = await PostAsync(client, "長いタグ", "Admin", tags: [new string('あ', 51)]);
        using var duplicateTags = await PostAsync(client, "タグ重複", "Admin", tags: ["言葉", " 言葉 "]);
        using var missingImage = await PostAsync(client, "画像なし", "Admin", includeImage: false);
        using var wrongFormat = await PostAsync(client, "未対応形式", "Admin", fileName: "image.gif");
        using var wrongImage = await PostAsync(client, "偽画像", "Admin", imageBytes: [1, 2, 3]);
        using var oversizedImage = await PostAsync(client, "大きすぎる画像", "Admin",
            imageBytes: new byte[5_000_001]);

        foreach (var response in new[]
                 { blankName, longName, tooManyTags, longTag, duplicateTags, missingImage, wrongFormat, wrongImage, oversizedImage })
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, images.UploadCount);
    }

    [Fact(DisplayName = "お題登録APIはお題とタグを保存し同名のお題を拒否する")]
    public async Task CreateTopic_SavesTopicAndTags_ThenRejectsSameName()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var name = $"お題-{Guid.NewGuid():N}";
        var secondName = $"別のお題-{Guid.NewGuid():N}";
        var tagNames = new[] { $"言葉-{Guid.NewGuid():N}", $"会話-{Guid.NewGuid():N}" };

        try
        {
            using var created = await PostAsync(client, $" {name} ", "Admin", tags: tagNames);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var id = body.RootElement.GetProperty("id").GetInt32();
            Assert.True(id > 0);

            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var topic = await db.Topics.Include(value => value.TopicTags).ThenInclude(link => link.Tag)
                .SingleAsync(value => value.Id == id);
            Assert.Equal(name, topic.Name);
            Assert.Equal(tagNames.Order(), topic.TopicTags.Select(link => link.Tag.Name).Order());
            Assert.Equal(1, images.UploadCount);

            using var second = await PostAsync(client, secondName, "Admin", tags: [tagNames[0]]);
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            using var secondBody = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
            Assert.True(secondBody.RootElement.GetProperty("id").GetInt32() > id);
            Assert.Equal(1, await db.Tags.CountAsync(tag => tag.Name == tagNames[0]));

            using var duplicate = await PostAsync(client, name, "Admin");
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal(2, images.UploadCount);
        }
        finally
        {
            // テスト専用DB内で、このテストが作った行だけを消す。
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            await db.Topics.Where(topic => topic.Name == name || topic.Name == secondName).ExecuteDeleteAsync();
            await db.Tags.Where(tag => tagNames.Contains(tag.Name)).ExecuteDeleteAsync();
        }
    }

    private static WebApplicationFactory<Program> CreateApp(FakeTopicImageStore images) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var connectionString = configuration.Build().GetConnectionString("TestConnection")
                    ?? throw new InvalidOperationException("TestConnection is required for API integration tests.");
                var connection = new NpgsqlConnectionStringBuilder(connectionString);
                // このテストはDBへ書き込むため、開発DBなどへの誤接続をここで拒否する。
                if (connection.Host != "127.0.0.1" || connection.Port != 5434 ||
                    connection.Database != "review_ogiri_test")
                    throw new InvalidOperationException("Refusing to modify a non-test database.");
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString
                });
            });
            builder.ConfigureTestServices(services =>
            {
                // 実ユーザーのDPAPI鍵をテストホストから読み込まない。
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                // HTTP経由の認可・保存を検証しつつ、実Blobへの書き込みは行わない。
                services.RemoveAll<ITopicImageStore>();
                services.AddSingleton<ITopicImageStore>(images);
                services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    options.DefaultAuthenticateScheme = "Test";
                    options.DefaultChallengeScheme = "Test";
                    options.DefaultForbidScheme = "Test";
                });
            });
        });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string name, string? role,
        string[]? tags = null, bool includeImage = true, byte[]? imageBytes = null,
        string fileName = "image.png", bool includeCsrf = true)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(name), "Name");
        foreach (var tag in tags ?? [])
            form.Add(new StringContent(tag), "Tags");
        if (includeImage)
        {
            var image = new ByteArrayContent(imageBytes ?? PngImage);
            image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(image, "Image", fileName);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
        if (role is not null)
            request.Headers.Add("X-Test-Role", role);
        if (includeCsrf)
        {
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
            if (role is not null)
                tokenRequest.Headers.Add("X-Test-Role", role);
            using var tokenResponse = await client.SendAsync(tokenRequest);
            tokenResponse.EnsureSuccessStatusCode();
            using var tokenBody = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
            request.Headers.Add("X-CSRF-TOKEN", tokenBody.RootElement.GetProperty("token").GetString());
        }
        return await client.SendAsync(request);
    }

    private sealed class FakeTopicImageStore : ITopicImageStore
    {
        public int UploadCount { get; private set; }

        public Task<string> UploadAsync(Stream image, string contentType, string extension,
            CancellationToken cancellationToken)
        {
            UploadCount++;
            return Task.FromResult($"test-{Guid.NewGuid():N}{extension}");
        }

        public Task DeleteAsync(string blobName, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(null);
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "test-user") };
            if (role == AuthorizationPolicies.AdminRole)
                claims.Add(new Claim(ClaimTypes.Role, AuthorizationPolicies.AdminRole));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
