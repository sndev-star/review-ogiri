using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

// 他コレクションのレビュー・お題テストも管理者を作成するため、初期管理者テストとの競合を防ぐ。
[CollectionDefinition("AdminUsers", DisableParallelization = true)]
public class AdminUsersCollection;

[Collection("AdminUsers")]
public partial class AuthFlowTests
{
    [Fact(DisplayName = "プロフィール編集は本人の公開情報だけを更新し、入力・認証・CSRFを検証する")]
    public async Task Profile_UpdatesOnlyAuthenticatedUsersPublicFields()
    {
        await using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"profile-{Guid.NewGuid():N}@example.test";
        var otherEmail = $"other-{Guid.NewGuid():N}@example.test";
        const string password = "profile-test-password-123";
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "編集前", Biography = "元の紹介", EmailConfirmed = true };
        var other = new ApplicationUser { UserName = otherEmail, Email = otherEmail, DisplayName = "他のユーザー", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        try
        {
            Assert.True((await users.CreateAsync(other, password)).Succeeded);
            using var client = app.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/mypage/profile")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await PutProfileAsync(client, new { displayName = "変更" })).StatusCode);
            (await PostLoginAsync(client, email, password)).EnsureSuccessStatusCode();
            var initial = await client.GetFromJsonAsync<ProfileResponse>("/api/mypage/profile");
            Assert.Equal("編集前", initial?.DisplayName);
            Assert.Equal("元の紹介", initial?.Biography);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PutAsJsonAsync("/api/mypage/profile", new { displayName = "変更" })).StatusCode);

            foreach (var invalid in new[] {
                new { displayName = "   ", biography = "" },
                new { displayName = new string('名', 31), biography = "" },
                new { displayName = "名前", biography = new string('文', 301) }
            })
                Assert.Equal(HttpStatusCode.BadRequest, (await PutProfileAsync(client, invalid)).StatusCode);

            // 入力に他人のID・認証情報・権限が含まれても公開情報以外を更新しない。
            using var saved = await PutProfileAsync(client, new {
                displayName = " 変更後 ", biography = "1行目\n2行目", userId = other.Id,
                email = "injected@example.test", isAdmin = true, password = "injected-password"
            });
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var updated = await saved.Content.ReadFromJsonAsync<ProfileResponse>();
            Assert.Equal("変更後", updated?.DisplayName);
            Assert.Equal("1行目\n2行目", updated?.Biography);
            var current = await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");
            Assert.Equal(email, current?.Email);
            Assert.False(current?.IsAdmin);
            var myPage = await client.GetFromJsonAsync<MyPageResponse>("/api/mypage");
            Assert.Equal("変更後", myPage?.DisplayName);
            Assert.Equal("1行目\n2行目", myPage?.Biography);

            Assert.Equal(HttpStatusCode.OK, (await PutProfileAsync(client, new { displayName = new string('名', 30), biography = new string('文', 300) })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await PutProfileAsync(client, new { displayName = "紹介なし", biography = "" })).StatusCode);
            Assert.Null((await client.GetFromJsonAsync<ProfileResponse>("/api/mypage/profile"))?.Biography);
            using var checkScope = app.Services.CreateScope();
            var checkUsers = checkScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var unchanged = await checkUsers.FindByIdAsync(other.Id);
            Assert.Equal("他のユーザー", unchanged?.DisplayName);
            var stored = await checkUsers.FindByIdAsync(user.Id);
            Assert.NotNull(stored);
            Assert.Equal(email, stored.UserName);
            Assert.True(await checkUsers.CheckPasswordAsync(stored, password));
            stored.DeletedAt = DateTimeOffset.UtcNow;
            Assert.True((await checkUsers.UpdateAsync(stored)).Succeeded);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/mypage/profile")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await PutProfileAsync(client, new { displayName = "退会後" })).StatusCode);
        }
        finally
        {
            // CreateAppで専用DBを検証済み。このテストが作ったユーザーだけを削除する。
            using var cleanup = app.Services.CreateScope();
            var cleanupUsers = cleanup.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            foreach (var id in new[] { user.Id, other.Id })
            {
                var created = await cleanupUsers.FindByIdAsync(id);
                if (created is not null) Assert.True((await cleanupUsers.DeleteAsync(created)).Succeeded);
            }
        }
    }

    private static async Task<HttpResponseMessage> PutProfileAsync(HttpClient client, object input)
    {
        using var csrf = await client.GetAsync("/api/auth/csrf");
        csrf.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/mypage/profile") { Content = JsonContent.Create(input) };
        request.Headers.Add("X-CSRF-TOKEN", body.RootElement.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }

    [Fact(DisplayName = "ログインは確認済み管理者を認証し、トークンなしの更新と未確認ユーザーを拒否する")]
    public async Task LoginAndLogout_RespectCookieAndCsrfBoundary()
    {
        await using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"login-{Guid.NewGuid():N}@example.test";
        const string password = "test-long-password-123";
        var user = new ApplicationUser
        {
            UserName = email, Email = email, DisplayName = "管理者テスト", Biography = "自己紹介\n2行目", EmailConfirmed = true
        };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        try
        {
            Assert.True((await users.AddToRoleAsync(user, AuthorizationPolicies.AdminRole)).Succeeded);
            using var client = app.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/mypage")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode);

            using var wrong = await PostLoginAsync(client, email, "wrong-password");
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

            using var login = await PostLoginAsync(client, email, password);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            var loggedIn = await login.Content.ReadFromJsonAsync<CurrentUserResponse>();
            Assert.NotNull(loggedIn);
            Assert.True(loggedIn.IsAdmin);

            using var myPage = await client.GetAsync("/api/mypage");
            Assert.Equal(HttpStatusCode.OK, myPage.StatusCode);
            Assert.True(myPage.Headers.CacheControl?.NoStore);
            var profile = await myPage.Content.ReadFromJsonAsync<MyPageResponse>();
            Assert.NotNull(profile);
            Assert.Equal(user.DisplayName, profile.DisplayName);
            Assert.Equal(user.Biography, profile.Biography);
            Assert.Equal(0, profile.ReviewCount);
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var topics = new[] {
                new Topic { Name = $"公開-{Guid.NewGuid():N}", ImageBlobName = "test", IsPublished = true },
                new Topic { Name = $"非公開-{Guid.NewGuid():N}", ImageBlobName = "test", IsPublished = false },
                new Topic { Name = $"削除-{Guid.NewGuid():N}", ImageBlobName = "test", IsPublished = true, DeletedAt = DateTimeOffset.UtcNow }
            };
            var reviews = topics.Select(topic => new Review {
                Topic = topic, AuthorId = user.Id, Rating = 4, Title = "テスト", Body = "本文", CreatedAt = DateTimeOffset.UtcNow
            }).ToArray();
            try
            {
                db.Reviews.AddRange(reviews);
                await db.SaveChangesAsync();
                var counted = await client.GetFromJsonAsync<MyPageResponse>("/api/mypage");
                Assert.Equal(1, counted?.ReviewCount);
            }
            finally
            {
                // テスト専用DBでこのテストが作成した行だけを片付ける。
                db.Reviews.RemoveRange(reviews);
                db.Topics.RemoveRange(topics);
                await db.SaveChangesAsync();
            }

            using var current = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsync("/api/auth/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);

            using var logout = await PostWithCsrfAsync(client, "/api/auth/logout", null);
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

            using var updateScope = app.Services.CreateScope();
            var updateUsers = updateScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var updatedUser = await updateUsers.FindByEmailAsync(email);
            Assert.NotNull(updatedUser);
            updatedUser.EmailConfirmed = false;
            Assert.True((await updateUsers.UpdateAsync(updatedUser)).Succeeded);
            using var unconfirmed = await PostLoginAsync(client, email, password);
            Assert.Equal(HttpStatusCode.Unauthorized, unconfirmed.StatusCode);
        }
        finally
        {
            // テスト専用DBで作成したユーザーだけを削除する。
            using var deleteScope = app.Services.CreateScope();
            var deleteUsers = deleteScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var createdUser = await deleteUsers.FindByEmailAsync(email);
            if (createdUser is not null)
                Assert.True((await deleteUsers.DeleteAsync(createdUser)).Succeeded);
        }
    }

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password) =>
        await PostWithCsrfAsync(client, "/api/auth/login", JsonContent.Create(new { email, password }));

    private static async Task<HttpResponseMessage> PostWithCsrfAsync(HttpClient client, string url, HttpContent? content)
    {
        using var csrf = await client.GetAsync("/api/auth/csrf");
        csrf.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        request.Headers.Add("X-CSRF-TOKEN", body.RootElement.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }

    private static WebApplicationFactory<Program> CreateApp() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            // テストホストからWindowsイベントログへ書き込まない。
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var connectionString = configuration.Build().GetConnectionString("TestConnection")
                    ?? throw new InvalidOperationException("TestConnection is required.");
                var connection = new NpgsqlConnectionStringBuilder(connectionString);
                // 認証テストはDBへ書き込むため、専用DB以外では実行しない。
                if (connection.Host != "127.0.0.1" || connection.Port != 5434 ||
                    connection.Database != "review_ogiri_test")
                    throw new InvalidOperationException("Refusing to modify a non-test database.");
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString
                });
            });
            builder.ConfigureTestServices(services =>
                services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });
}
