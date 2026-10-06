using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Reviews;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

// 公開一覧の件数に投稿テストのお題が混ざらないよう、お題DBテストと直列化する。
[Collection("Topic database")]
public class ReviewCreationTests
{
    [Theory(DisplayName = "一般ユーザーと管理者はCookie認証で投稿でき、他人の投稿者IDを指定できない")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_ReturnsSavedContentWithAuthenticatedAuthor(bool admin)
    {
        await using var session = await Session.CreateAsync(admin);
        using var response = await session.PostAsync(new {
            rating = 5, title = "　毎朝の相棒　", body = " \r\nあと5分。\r\n気づけば30分。\n ",
            authorId = "another-user", id = 9999, createdAt = "2000-01-01T00:00:00Z"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedReviewResponse>();
        Assert.NotNull(created);
        Assert.True(created.Id > 0);
        Assert.Equal(session.TopicId, created.TopicId);
        Assert.Equal(session.AuthorId, created.AuthorId);
        Assert.Equal(5, created.Rating);
        Assert.Equal("毎朝の相棒", created.Title);
        Assert.Equal("あと5分。\r\n気づけば30分。", created.Body);
        Assert.True(created.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.Null(created.UpdatedAt);
        using var scope = session.App.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>().Reviews.SingleAsync(review => review.Id == created.Id);
        Assert.Equal(created.Title, saved.Title);
        Assert.Equal(created.Body, saved.Body);
        Assert.Equal(created.CreatedAt, saved.CreatedAt);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.TryGetProperty("email", out _));
        Assert.False(json.RootElement.TryGetProperty("author", out _));
    }

    [Fact(DisplayName = "未ログイン・CSRF不備・Cookie発行後の退会や未確認状態では投稿を拒否する")]
    public async Task Create_EnforcesAuthenticationAndCsrf()
    {
        await using var session = await Session.CreateAsync();
        using var anonymous = session.App.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync(session.Endpoint, ValidInput())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await session.Client.PostAsJsonAsync(session.Endpoint, ValidInput())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await session.PostAsync(ValidInput(), token: "invalid-csrf")).StatusCode);
        using var scope = session.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var author = (await users.FindByIdAsync(session.AuthorId))!;
        author.DeletedAt = DateTimeOffset.UtcNow;
        Assert.True((await users.UpdateAsync(author)).Succeeded);
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.PostAsync(ValidInput())).StatusCode);
        author.DeletedAt = null;
        author.EmailConfirmed = false;
        Assert.True((await users.UpdateAsync(author)).Succeeded);
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.PostAsync(ValidInput())).StatusCode);
        Assert.Equal(0, await session.CountAsync());
    }

    [Fact(DisplayName = "入力不足・評価範囲外・小数評価・空白のみ・文字数超過は400で保存しない")]
    public async Task Create_RejectsInvalidInput()
    {
        await using var session = await Session.CreateAsync();
        foreach (var input in new object[] {
            new {}, new { title = "タイトル", body = "本文" },
            new { rating = 1.5, title = "タイトル", body = "本文" },
            new { rating = 0, title = "タイトル", body = "本文" },
            new { rating = 6, title = "タイトル", body = "本文" },
            new { rating = 3, title = (string?)null, body = "本文" },
            new { rating = 3, title = " \t\n　", body = "本文" },
            new { rating = 3, title = new string('あ', 51), body = "本文" },
            new { rating = 3, title = "タイトル", body = (string?)null },
            new { rating = 3, title = "タイトル", body = " \t\n　" },
            new { rating = 3, title = "タイトル", body = new string('あ', 3001) }
        })
        {
            using var response = await session.PostAsync(input);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(problem.RootElement.TryGetProperty("errors", out _));
        }
        Assert.Equal(0, await session.CountAsync());
    }

    [Fact(DisplayName = "前後の空白除去後の上限50・3000文字を受け付ける")]
    public async Task Create_AcceptsLengthBoundariesAfterTrimming()
    {
        await using var session = await Session.CreateAsync();
        using var response = await session.PostAsync(new { rating = 1, title = " " + new string('あ', 50) + " ", body = "\n" + new string('い', 3000) + "\n" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        Assert.Equal(50, created.Title.Length);
        Assert.Equal(3000, created.Body.Length);
    }

    [Fact(DisplayName = "存在しないお題と削除済みのお題への投稿は404で保存しない")]
    public async Task Create_RejectsMissingAndDeletedTopics()
    {
        await using var session = await Session.CreateAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await session.PostAsync(ValidInput(), topicId: int.MaxValue)).StatusCode);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var topic = await db.Topics.SingleAsync(topic => topic.Id == session.TopicId);
        topic.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await session.PostAsync(ValidInput())).StatusCode);
        Assert.Equal(0, await session.CountAsync());
    }

    [Fact(DisplayName = "同時の二重投稿でも1件だけ保存し、投稿済みレビューを上書きしない")]
    public async Task Create_RejectsConcurrentAndSubsequentDuplicates()
    {
        await using var session = await Session.CreateAsync();
        var token = await session.GetTokenAsync();
        var responses = await Task.WhenAll(session.PostAsync(ValidInput(), token: token), session.PostAsync(ValidInput(), token: token));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, await session.CountAsync());
            using var duplicate = await session.PostAsync(new { rating = 1, title = "上書き", body = "上書きしない" });
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            using var scope = session.App.Services.CreateScope();
            var saved = await scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>().Reviews.SingleAsync(review => review.TopicId == session.TopicId);
            Assert.Equal("タイトル", saved.Title);
            Assert.Equal("本文", saved.Body);
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Fact(DisplayName = "公開レビューの全文を取得でき、退会済みの投稿者名と個人情報を公開しない")]
    public async Task Read_ReturnsPublicContentAndMasksWithdrawnAuthor()
    {
        await using var session = await Session.CreateAsync();
        using var post = await session.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        using var anonymous = session.App.CreateClient();
        var detail = (await anonymous.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{created.Id}"))!;
        Assert.Equal(created.Title, detail.Title);
        Assert.Equal(created.Body, detail.Body);
        Assert.Equal(session.TopicId, detail.TopicId);
        Assert.Equal("投稿テスト", detail.AuthorName);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var author = await db.Users.SingleAsync(user => user.Id == session.AuthorId);
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var response = await anonymous.GetAsync($"/api/reviews/{created.Id}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("退会済みユーザー", json.RootElement.GetProperty("authorName").GetString());
        Assert.False(json.RootElement.TryGetProperty("authorId", out _));
        Assert.False(json.RootElement.TryGetProperty("email", out _));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/reviews/{int.MaxValue}")).StatusCode);
        var topic = await db.Topics.SingleAsync(topic => topic.Id == session.TopicId);
        topic.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/reviews/{created.Id}")).StatusCode);
    }

    [Fact(DisplayName = "自分の投稿確認は本人のレビューだけを返し、未ログイン・退会済みを拒否する")]
    public async Task ReadMine_EnforcesOwnershipAndAuthentication()
    {
        await using var session = await Session.CreateAsync();
        await using var other = await Session.CreateAsync();
        var endpoint = $"/api/topics/{session.TopicId}/reviews/mine";
        using var anonymous = session.App.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await session.Client.GetAsync(endpoint)).StatusCode);
        using var post = await session.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        var mine = await session.Client.GetFromJsonAsync<JsonElement>(endpoint);
        Assert.Equal(created.Id, mine.GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync(endpoint)).StatusCode);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var author = await db.Users.SingleAsync(user => user.Id == session.AuthorId);
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.Client.GetAsync(endpoint)).StatusCode);
    }

    [Fact(DisplayName = "お題レビュー一覧は新着順でページングし、集計・退会者の匿名化・非公開を守る")]
    public async Task ReadList_ReturnsPagesAndActualSummary()
    {
        var sessions = new List<Session>();
        try
        {
            for (var index = 0; index < 7; index++) sessions.Add(await Session.CreateAsync());
            var session = sessions[0];
            using var scope = session.App.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var reviews = sessions.Select((author, index) => new Review {
                TopicId = session.TopicId, AuthorId = author.AuthorId, Rating = index % 5 + 1,
                Title = $"レビュー{index}", Body = "本文\n改行", CreatedAt = DateTimeOffset.UtcNow.AddMinutes(index)
            }).ToArray();
            db.Reviews.AddRange(reviews);
            var withdrawn = await db.Users.SingleAsync(user => user.Id == sessions[6].AuthorId);
            withdrawn.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            using var anonymous = session.App.CreateClient();
            var endpoint = $"/api/topics/{session.TopicId}/reviews";
            var first = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint))!;
            var second = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?page=2"))!;
            Assert.Equal(7, first.TotalCount);
            Assert.Equal(6, first.Items.Count);
            Assert.Equal(reviews[6].Id, first.Items[0].Id);
            Assert.Equal("退会済みユーザー", first.Items[0].AuthorName);
            Assert.Equal("本文\n改行", first.Items[0].Body);
            Assert.Equal(reviews[0].Id, Assert.Single(second.Items).Id);
            var detail = (await anonymous.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{session.TopicId}"))!;
            Assert.Equal(7, detail.ReviewCount);
            Assert.Equal(reviews.Average(review => review.Rating), detail.AverageRating);
            var json = await anonymous.GetStringAsync(endpoint);
            Assert.DoesNotContain("authorId", json);
            Assert.DoesNotContain("email", json);
            Assert.Empty((await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?page=3"))!.Items);
            Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync(endpoint + "?page=0")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync(endpoint + "?page=2147483647")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/topics/2147483647/reviews")).StatusCode);
            var empty = (await anonymous.GetFromJsonAsync<ReviewPageResponse>($"/api/topics/{sessions[1].TopicId}/reviews"))!;
            Assert.Empty(empty.Items);
            Assert.Equal(0, empty.TotalCount);
            var emptyDetail = (await anonymous.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{sessions[1].TopicId}"))!;
            Assert.Null(emptyDetail.AverageRating);
            Assert.Equal(0, emptyDetail.ReviewCount);
            var topic = await db.Topics.SingleAsync(topic => topic.Id == session.TopicId);
            topic.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(endpoint)).StatusCode);
        }
        finally
        {
            // 対象お題のレビューを先に片付けてから、参照していた投稿者を削除する。
            foreach (var session in sessions) await session.DisposeAsync();
        }
    }

    private static object ValidInput() => new { rating = 3, title = "タイトル", body = "本文" };

    private sealed class Session(WebApplicationFactory<Program> app, HttpClient client, string authorId, int topicId) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> App { get; } = app;
        public HttpClient Client { get; } = client;
        public string AuthorId { get; } = authorId;
        public int TopicId { get; } = topicId;
        public string Endpoint => $"/api/topics/{TopicId}/reviews";

        public async Task<string> GetTokenAsync()
        {
            var body = await Client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
            return body.GetProperty("token").GetString()!;
        }
        public async Task<HttpResponseMessage> PostAsync(object input, string? token = null, int? topicId = null)
        {
            token ??= await GetTokenAsync();
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/topics/{topicId ?? TopicId}/reviews") { Content = JsonContent.Create(input) };
            request.Headers.Add("X-CSRF-TOKEN", token);
            return await Client.SendAsync(request);
        }
        public async Task<int> CountAsync()
        {
            using var scope = App.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>().Reviews.IgnoreQueryFilters()
                .CountAsync(review => review.TopicId == TopicId);
        }
        public static async Task<Session> CreateAsync(bool admin = false)
        {
            var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => {
                builder.UseEnvironment("Development");
                builder.ConfigureLogging(logging => logging.ClearProviders());
                builder.ConfigureAppConfiguration((_, configuration) => {
                    var connectionString = configuration.Build().GetConnectionString("TestConnection")
                        ?? throw new InvalidOperationException("TestConnection is required.");
                    var connection = new NpgsqlConnectionStringBuilder(connectionString);
                    // 書き込みと後片付けはこのプロジェクトのテスト専用DB以外では実行しない。
                    if (connection.Host != "127.0.0.1" || connection.Port != 5434 || connection.Database != "review_ogiri_test")
                        throw new InvalidOperationException("Refusing to modify a non-test database.");
                    configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString });
                });
                builder.ConfigureTestServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
            });
            var client = app.CreateClient();
            using var scope = app.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"review-api-{Guid.NewGuid():N}@example.test";
            const string password = "test-review-password";
            var user = new ApplicationUser { Email = email, UserName = email, DisplayName = "投稿テスト", EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            if (admin) Assert.True((await users.AddToRoleAsync(user, AuthorizationPolicies.AdminRole)).Succeeded);
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var topic = new Topic { Name = "投稿API-" + Guid.NewGuid().ToString("N"), ImageBlobName = "test.png" };
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
            var session = new Session(app, client, user.Id, topic.Id);
            try
            {
                using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password }) };
                loginRequest.Headers.Add("X-CSRF-TOKEN", await session.GetTokenAsync());
                using var login = await client.SendAsync(loginRequest);
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                return session;
            }
            catch { await session.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            // テストで作成したレビュー→お題→投稿者の順に削除し、既存データには触れない。
            using var scope = App.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            await db.Reviews.IgnoreQueryFilters().Where(review => review.TopicId == TopicId).ExecuteDeleteAsync();
            await db.Topics.IgnoreQueryFilters().Where(topic => topic.Id == TopicId).ExecuteDeleteAsync();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(AuthorId);
            if (user is not null) Assert.True((await users.DeleteAsync(user)).Succeeded);
            Client.Dispose();
            await App.DisposeAsync();
        }
    }
}
