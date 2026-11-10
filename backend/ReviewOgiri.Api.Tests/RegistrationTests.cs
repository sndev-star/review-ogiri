using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

[Collection("AdminUsers")]
public class RegistrationTests
{
    [Fact(DisplayName = "一般登録は未確認・権限なしで保存し、確認後のみログイン可能でリンクは一度だけ使える")]
    public async Task RegisterConfirmLogin_RespectsBoundaries()
    {
        await using var app = CreateApp();
        using var client = app.CreateClient();
        var email = $"register-{Guid.NewGuid():N}@example.test";
        try
        {
            using var response = await Post(client, "register", Input(email));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var confirmation = await response.Content.ReadFromJsonAsync<ConfirmationResponse>();
            Assert.NotNull(confirmation?.LocalConfirmationUrl);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            using var scope = app.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.Equal("表示名", user.DisplayName);
            Assert.False(user.EmailConfirmed);
            Assert.Empty(await users.GetRolesAsync(user));
            Assert.True(await users.CheckPasswordAsync(user, "aaaaaaaa"));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
            using var wrong = await Post(client, "login", new { email, password = "wrong-password" });
            Assert.DoesNotContain("EMAIL_UNCONFIRMED", await wrong.Content.ReadAsStringAsync());
            using var pending = await Post(client, "login", new { email, password = "aaaaaaaa" });
            Assert.Equal(HttpStatusCode.Unauthorized, pending.StatusCode);
            Assert.Contains("EMAIL_UNCONFIRMED", await pending.Content.ReadAsStringAsync());
            var input = FromLink(confirmation.LocalConfirmationUrl);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "confirm-email", new { input.UserId, token = "invalid" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(client, "confirm-email", input)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "confirm-email", input)).StatusCode);
            using var login = await Post(client, "login", new { email, password = "aaaaaaaa" });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.False((await login.Content.ReadFromJsonAsync<CurrentUserResponse>())!.IsAdmin);
        }
        finally { await DeleteUser(app, email); }
    }

    [Fact(DisplayName = "登録はCSRF・同意・文字数・確認欄を検証し、大文字小文字違いのメールを重複として拒否する")]
    public async Task Register_ValidatesInputAndDuplicateEmail()
    {
        await using var app = CreateApp();
        using var client = app.CreateClient();
        var email = $"validation-{Guid.NewGuid():N}@example.test";
        try
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/register", Input(email))).StatusCode);
            foreach (var invalid in new[] {
                Input(email) with { DisplayName = "  " }, Input(email) with { DisplayName = new string('あ', 31) },
                Input(email) with { Email = "invalid" }, Input(email) with { Password = "1234567", PasswordConfirmation = "1234567" },
                Input(email) with { Password = new string('a', 65) }, Input(email) with { PasswordConfirmation = "different" },
                Input(email) with { AcceptedPolicies = false } })
                Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "register", invalid)).StatusCode);
            // 入力エラーではDBにユーザーを作らない。
            using var scope = app.Services.CreateScope();
            Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email));
            Assert.Equal(HttpStatusCode.Created, (await Post(client, "register", Input(email))).StatusCode);
            // IP制限の窓はテスト用に緩和し、重複検証と独立して検証する。
            Assert.Equal(HttpStatusCode.Conflict, (await Post(client, "register", Input(email.ToUpperInvariant()))).StatusCode);
        }
        finally { await DeleteUser(app, email); }
    }

    [Fact(DisplayName = "確認リンク再発行は60秒間隔で旧リンクを無効化し、期限切れリンクを拒否する")]
    public async Task Resend_InvalidatesPreviousTokenAndRejectsExpiredToken()
    {
        await using var app = CreateApp();
        using var client = app.CreateClient();
        var email = $"resend-{Guid.NewGuid():N}@example.test";
        try
        {
            using var created = await Post(client, "register", Input(email));
            var original = FromLink((await created.Content.ReadFromJsonAsync<ConfirmationResponse>())!.LocalConfirmationUrl!);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(client, "resend-confirmation", new { email })).StatusCode);
            // 時間待ちの代わりに、このテストが作ったアドレスのキャッシュ期限だけを除く。
            using var scope = app.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()
                .Remove("email-confirmation:" + users.NormalizeEmail(email));
            using var resent = await Post(client, "resend-confirmation", new { email });
            Assert.Equal(HttpStatusCode.OK, resent.StatusCode);
            var renewed = FromLink((await resent.Content.ReadFromJsonAsync<ConfirmationResponse>())!.LocalConfirmationUrl!);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "confirm-email", original)).StatusCode);
            // 有効期限をテスト内だけ過去扱いにし、Identityの期限検証を確認する。
            var options = scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>();
            options.Value.TokenLifespan = TimeSpan.FromSeconds(-1);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "confirm-email", renewed)).StatusCode);
            options.Value.TokenLifespan = TimeSpan.FromHours(24);
            Assert.Equal(HttpStatusCode.OK, (await Post(client, "confirm-email", renewed)).StatusCode);
        }
        finally { await DeleteUser(app, email); }
    }

    [Theory(DisplayName = "本番環境と外部ホストではローカル確認URLを公開せずユーザーも作らない")]
    [InlineData("Production", "https://localhost")]
    [InlineData("Development", "http://external.example.test")]
    public async Task Register_BlocksNonLocalDelivery(string environment, string baseAddress)
    {
        await using var app = CreateApp(environment);
        using var client = app.CreateClient(new() { BaseAddress = new Uri(baseAddress) });
        var email = $"blocked-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(client, "register", Input(email))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(client, "resend-confirmation", new { email })).StatusCode);
        using var scope = app.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email));
    }

    [Fact(DisplayName = "送信失敗後も未確認登録を再送でき、確認リンクはメールだけに含まれる")]
    public async Task Register_ResendsAfterDeliveryFailure()
    {
        using var transport = new ConfirmationTransport();
        await using var app = CreateApp("Production", transport: transport);
        using var client = app.CreateClient(new() { BaseAddress = new Uri("https://other.example.test") });
        var email = $"delivery-{Guid.NewGuid():N}@example.test";
        try
        {
            using var created = await Post(client, "register", Input(email));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var registration = (await created.Content.ReadFromJsonAsync<ConfirmationResponse>())!;
            Assert.Null(registration.LocalConfirmationUrl);
            Assert.Contains("送信できませんでした", registration.Message);

            using var scope = app.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.False((await users.FindByEmailAsync(email))!.EmailConfirmed);
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()
                .Remove("email-confirmation:" + users.NormalizeEmail(email));

            using var resent = await Post(client, "resend-confirmation", new { email });
            Assert.Equal(HttpStatusCode.OK, resent.StatusCode);
            Assert.Null((await resent.Content.ReadFromJsonAsync<ConfirmationResponse>())!.LocalConfirmationUrl);
            Assert.Equal(2, transport.Messages.Count);
            var payload = transport.Messages[1];
            Assert.Equal(email, payload.GetProperty("to")[0].GetString());
            Assert.Equal("no-reply@notify.example.test", payload.GetProperty("from").GetString());
            var link = Assert.Single(payload.GetProperty("text").GetString()!.Split('\n'),
                line => line.StartsWith("https://site.example.test/confirm-email#"));
            Assert.Equal(HttpStatusCode.OK, (await Post(client, "confirm-email", FromLink(link))).StatusCode);
        }
        finally { await DeleteUser(app, email); }
    }

    [Fact(DisplayName = "パスワード再設定に成功すると発行済みリンクと既存セッションが無効になる")]
    public async Task PasswordReset_InvalidatesAllLinksAndOldSessionOnSuccess()
    {
        using var transport = new ConfirmationTransport(failFirst: false);
        await using var app = CreateApp("Production", transport: transport);
        using var client = app.CreateClient(new() { BaseAddress = new Uri("https://other.example.test") });
        var email = $"reset-{Guid.NewGuid():N}@example.test";
        const string oldPassword = "original-password";
        const string newPassword = "replacement-password";

        try
        {
            using var scope = app.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "再設定テスト" };
            Assert.True((await users.CreateAsync(user, oldPassword)).Succeeded);

            using var unconfirmed = await Post(client, "forgot-password", new { email });
            using var unknown = await Post(client, "forgot-password", new { email = $"missing-{Guid.NewGuid():N}@example.test" });
            Assert.Equal(HttpStatusCode.OK, unconfirmed.StatusCode);
            Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
            var notice = await unknown.Content.ReadAsStringAsync();
            Assert.Equal(notice, await unconfirmed.Content.ReadAsStringAsync());
            Assert.Empty(transport.Messages);

            Assert.True((await users.ConfirmEmailAsync(user, await users.GenerateEmailConfirmationTokenAsync(user))).Succeeded);
            using var loggedIn = await Post(client, "login", new { email, password = oldPassword });
            Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);

            var cache = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            var cooldownKey = "password-reset:" + users.NormalizeEmail(email);
            cache.Remove(cooldownKey);
            using var first = await Post(client, "forgot-password", new { email });
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(notice, await first.Content.ReadAsStringAsync());
            using var limited = await Post(client, "forgot-password", new { email = email.ToUpperInvariant() });
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            cache.Remove(cooldownKey);
            using var second = await Post(client, "forgot-password", new { email });
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal(2, transport.Messages.Count);
            var links = transport.Messages.Select(payload =>
                FromLink(Assert.Single(payload.GetProperty("text").GetString()!.Split('\n'),
                    line => line.StartsWith("https://site.example.test/reset-password#")))).ToArray();

            object ResetForm(ConfirmEmailRequest link, string confirmation) => new
                { link.UserId, link.Token, password = newPassword, passwordConfirmation = confirmation };
            using var mismatched = await Post(client, "reset-password", ResetForm(links[0], oldPassword));
            Assert.Equal(HttpStatusCode.BadRequest, mismatched.StatusCode);
            using var reset = await Post(client, "reset-password", ResetForm(links[0], newPassword));
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

            foreach (var link in links)
            {
                using var used = await Post(client, "reset-password", ResetForm(link, newPassword));
                Assert.Equal(HttpStatusCode.BadRequest, used.StatusCode);
            }

            using var session = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, session.StatusCode);
            using var oldLogin = await Post(client, "login", new { email, password = oldPassword });
            Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
            using var newLogin = await Post(client, "login", new { email, password = newPassword });
            Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        }
        finally { await DeleteUser(app, email); }
    }

    [Fact(DisplayName = "管理者の手動整理は対象だけを削除し、確認済み・登録日時不明のアカウントを保持する")]
    public async Task Cleanup_DeletesOnlyEligibleUsersAndAllowsReregistration()
    {
        await using var app = CreateApp();
        using var admin = app.CreateClient();
        using var anonymous = app.CreateClient();
        using var member = app.CreateClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var suffix = Guid.NewGuid().ToString("N");
        var email = $"cleanup-{suffix}@example.test";
        var adminEmail = $"cleanup-admin-{suffix}@example.test";
        var memberEmail = $"cleanup-member-{suffix}@example.test";
        var confirmedEmail = $"cleanup-confirmed-{suffix}@example.test";
        var unknownDateEmail = $"cleanup-unknown-{suffix}@example.test";
        var recentEmail = $"cleanup-recent-{suffix}@example.test";
        const string endpoint = "/api/admin/unconfirmed-accounts";
        // テスト専用DBで、このテストが設定した過去の日時に限り削除する。
        var cutoff = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        async Task<ApplicationUser> Create(string address, DateTimeOffset? date, bool confirmed)
        {
            var user = new ApplicationUser { UserName = address, Email = address, DisplayName = "整理テスト",
                EmailConfirmed = confirmed, RegisteredAt = date };
            Assert.True((await users.CreateAsync(user, "aaaaaaaa")).Succeeded);
            return user;
        }

        async Task<HttpResponseMessage> Cleanup(DateTimeOffset date)
        {
            var csrf = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/auth/csrf");
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint + "/cleanup")
                { Content = JsonContent.Create(new { cutoff = date }) };
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await admin.SendAsync(request);
        }

        try
        {
            var adminUser = await Create(adminEmail, cutoff, true);
            Assert.True((await users.AddToRoleAsync(adminUser, AuthorizationPolicies.AdminRole)).Succeeded);
            await Create(memberEmail, cutoff, true);
            var eligibleBeforeConfirmation = await Create(confirmedEmail, cutoff, false);
            await Create(unknownDateEmail, null, false);
            await Create(recentEmail, DateTimeOffset.UtcNow.AddDays(-6), false);
            using var registration = await Post(anonymous, "register", Input(email));
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
            var stored = await db.Users.AsNoTracking().SingleAsync(user => user.Email == email);
            Assert.NotNull(stored.RegisteredAt);
            await db.Users.Where(user => user.Id == stored.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.RegisteredAt, cutoff));

            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "login", new { email = adminEmail, password = "aaaaaaaa" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(member, "login", new { email = memberEmail, password = "aaaaaaaa" })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(endpoint)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(endpoint)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(endpoint + "/cleanup", new { cutoff })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Cleanup(DateTimeOffset.UtcNow)).StatusCode);

            var preview = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>(endpoint);
            Assert.True(preview.GetProperty("eligibleCount").GetInt32() >= 2);
            Assert.True((await users.ConfirmEmailAsync(eligibleBeforeConfirmation,
                await users.GenerateEmailConfirmationTokenAsync(eligibleBeforeConfirmation))).Succeeded);
            using var deleted = await Cleanup(cutoff);
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
            Assert.Equal(1, (await deleted.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("deletedCount").GetInt32());
            Assert.False(await db.Users.AnyAsync(user => user.Email == email));
            Assert.Equal(5, await db.Users.CountAsync(user => user.Email != email && user.Email!.EndsWith(suffix + "@example.test")));
            using var again = await Post(anonymous, "register", Input(email));
            Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        }
        finally
        {
            foreach (var address in new[] { email, adminEmail, memberEmail, confirmedEmail, unknownDateEmail, recentEmail })
                await DeleteUser(app, address);
        }
    }

    private record Form(string DisplayName, string Email, string Password, string PasswordConfirmation, bool AcceptedPolicies);
    [Fact(DisplayName = "登録関連APIは同じIPからの過剰な操作を制限する")]
    public async Task RegistrationEndpoints_ApplyIpRateLimit()
    {
        await using var app = CreateApp(relaxRateLimit: false);
        using var client = app.CreateClient();
        for (var index = 0; index < 10; index++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "confirm-email", new { userId = "missing", token = "invalid" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(client, "confirm-email", new { userId = "missing", token = "invalid" })).StatusCode);
    }

    private static Form Input(string email) => new(" 表示名 ", $" {email} ", "aaaaaaaa", "aaaaaaaa", true);
    private static ConfirmEmailRequest FromLink(string link)
    {
        var query = QueryHelpers.ParseQuery(link[(link.IndexOf('#') + 1)..]);
        return new() { UserId = query["userId"].ToString(), Token = query["token"].ToString() };
    }
    private static async Task<HttpResponseMessage> Post(HttpClient client, string endpoint, object body)
    {
        var csrf = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/" + endpoint) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }
    private static async Task DeleteUser(WebApplicationFactory<Program> app, string email)
    {
        // 接続先検証済みのテストDBで、このテストが作ったユーザーだけを削除する。
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is not null) Assert.True((await users.DeleteAsync(user)).Succeeded);
    }
    private static WebApplicationFactory<Program> CreateApp(string environment = "Development", bool relaxRateLimit = true,
        ConfirmationTransport? transport = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddUserSecrets<Program>(optional: true);
                var connectionString = configuration.Build().GetConnectionString("TestConnection")
                    ?? throw new InvalidOperationException("TestConnection is required.");
                var connection = new NpgsqlConnectionStringBuilder(connectionString);
                if (connection.Host != "127.0.0.1" || connection.Port != 5434 || connection.Database != "review_ogiri_test")
                    throw new InvalidOperationException("Refusing to modify a non-test database.");
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["Resend:ApiKey"] = transport is null ? null : "test-key",
                    ["Resend:From"] = "no-reply@notify.example.test",
                    ["Resend:SiteUrl"] = "https://site.example.test"
                });
            });
            builder.ConfigureTestServices(services => {
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                if (transport is not null)
                    services.AddHttpClient<ConfirmationEmailSender>().ConfigurePrimaryHttpMessageHandler(() => transport);
                // 入力パターンのテストがIP制限に左右されないよう、テストだけ許可数を増やす。
                if (relaxRateLimit)
                {
                    services.RemoveAll<IConfigureOptions<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>>();
                    services.Configure<Microsoft.AspNetCore.RateLimiting.RateLimiterOptions>(options =>
                        options.AddPolicy("registration", _ => System.Threading.RateLimiting.RateLimitPartition.GetNoLimiter("test")));
                }
            });
        });

    private sealed class ConfirmationTransport(bool failFirst = true) : HttpMessageHandler
    {
        public List<System.Text.Json.JsonElement> Messages { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https://api.resend.com/emails", request.RequestUri?.AbsoluteUri);
            Assert.Equal("Bearer test-key", request.Headers.Authorization?.ToString());
            Messages.Add(await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(cancellationToken));
            return new HttpResponseMessage(failFirst && Messages.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        }
    }
}
