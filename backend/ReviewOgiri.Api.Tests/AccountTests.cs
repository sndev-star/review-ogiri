using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Reviews;

namespace ReviewOgiri.Api.Tests;

public partial class AuthFlowTests
{
    [Fact(DisplayName = "パスワード変更は本人・CSRF・入力を検証し、現在の端末だけログインを維持する")]
    public async Task PasswordChange_ValidatesInputAndRefreshesCurrentSession()
    {
        // CreateAppは書き込み前に5434番のreview_ogiri_testを検証する。
        await using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"password-{Guid.NewGuid():N}@example.test";
        const string password = "old-password";
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "変更テスト", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        try
        {
            using var client = app.CreateClient();
            using var otherDevice = app.CreateClient();
            var valid = new { currentPassword = password, newPassword = "new-password", passwordConfirmation = "new-password" };
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAccountAsync(client, HttpMethod.Put, "/password", valid)).StatusCode);
            (await PostLoginAsync(client, email, password)).EnsureSuccessStatusCode();
            (await PostLoginAsync(otherDevice, email, password)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/mypage/account/password", valid)).StatusCode);
            foreach (var input in new[] {
                new { currentPassword = "", newPassword = "new-password", passwordConfirmation = "new-password" },
                new { currentPassword = password, newPassword = "short", passwordConfirmation = "short" },
                new { currentPassword = password, newPassword = new string('a', 65), passwordConfirmation = new string('a', 65) },
                new { currentPassword = password, newPassword = password, passwordConfirmation = password },
                new { currentPassword = password, newPassword = "new-password", passwordConfirmation = "different" },
                new { currentPassword = password, newPassword = "new-password", passwordConfirmation = "" }
            }) Assert.Equal(HttpStatusCode.BadRequest, (await SendAccountAsync(client, HttpMethod.Put, "/password", input)).StatusCode);
            using var incorrect = await SendAccountAsync(client, HttpMethod.Put, "/password",
                new { currentPassword = "wrong-password", newPassword = "new-password", passwordConfirmation = "new-password" });
            Assert.Equal(HttpStatusCode.BadRequest, incorrect.StatusCode);
            Assert.Contains("currentPassword", await incorrect.Content.ReadAsStringAsync());

            // 新規パスワードは文字種の組み合わせ不要。8文字と64文字の境界を実際に変更して確認する。
            var current = password;
            foreach (var next in new[] { new string('a', 8), new string('a', 64) })
            {
                using var changed = await SendAccountAsync(client, HttpMethod.Put, "/password",
                    new { currentPassword = current, newPassword = next, passwordConfirmation = next, userId = "ignored-other-user" });
                Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
                current = next;
            }
            Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/auth/me")).StatusCode);
            using var fresh = app.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostLoginAsync(fresh, email, password)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await PostLoginAsync(fresh, email, current)).StatusCode);
        }
        finally
        {
            using var cleanup = app.Services.CreateScope();
            var cleanupUsers = cleanup.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var created = await cleanupUsers.FindByIdAsync(user.Id);
            if (created is not null) Assert.True((await cleanupUsers.DeleteAsync(created)).Succeeded);
        }
    }

    [Fact(DisplayName = "退会は本人の個人情報と押した票を削除し、レビュー・受けた票を保持して全端末の認証を無効にする")]
    public async Task AccountDeletion_AnonymizesOnlySelfAndKeepsReviews()
    {
        await using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"delete-{Guid.NewGuid():N}@example.test";
        var otherEmail = $"keep-{Guid.NewGuid():N}@example.test";
        const string password = "delete-test-password";
        var self = new ApplicationUser { UserName = email, Email = email, DisplayName = "削除前", Biography = "個人情報", EmailConfirmed = true, PhoneNumber = "000-0000" };
        var other = new ApplicationUser { UserName = otherEmail, Email = otherEmail, DisplayName = "保持する人", EmailConfirmed = true };
        var topic = new Topic { Name = $"退会-{Guid.NewGuid():N}", ImageBlobName = "test", IsPublished = true };
        var hidden = new Topic { Name = $"退会非公開-{Guid.NewGuid():N}", ImageBlobName = "test", IsPublished = false };
        Assert.True((await users.CreateAsync(self, password)).Succeeded);
        try
        {
            Assert.True((await users.CreateAsync(other, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(self, AuthorizationPolicies.AdminRole)).Succeeded);
            await users.AddClaimAsync(self, new System.Security.Claims.Claim("personal", "private"));
            await users.SetAuthenticationTokenAsync(self, "test", "token", "private-token");
            var mine = new Review { Topic = topic, AuthorId = self.Id, Rating = 4, Title = "保持するレビュー", Body = "残す本文" };
            var theirs = new Review { Topic = topic, AuthorId = other.Id, Rating = 3, Title = "他のレビュー", Body = "本文" };
            var privateReview = new Review { Topic = hidden, AuthorId = other.Id, Rating = 3, Title = "非公開", Body = "本文" };
            db.Reviews.AddRange(mine, theirs, privateReview);
            await db.SaveChangesAsync();
            db.ReviewHelpfulVotes.AddRange(
                new ReviewHelpfulVote { ReviewId = mine.Id, VoterId = other.Id },
                new ReviewHelpfulVote { ReviewId = theirs.Id, VoterId = self.Id },
                new ReviewHelpfulVote { ReviewId = privateReview.Id, VoterId = self.Id });
            await db.SaveChangesAsync();
            using var client = app.CreateClient();
            using var otherDevice = app.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAccountAsync(client, HttpMethod.Delete)).StatusCode);
            (await PostLoginAsync(client, email, password)).EnsureSuccessStatusCode();
            (await PostLoginAsync(otherDevice, email, password)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync("/api/mypage/account")).StatusCode);
            // 対象IDを送ってもCookie本人のみが退会する。
            Assert.Equal(HttpStatusCode.NoContent, (await SendAccountAsync(client, HttpMethod.Delete, input: new { userId = other.Id })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/admin/topics")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostLoginAsync(client, email, password)).StatusCode);
            using var checkScope = app.Services.CreateScope();
            var check = checkScope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var deleted = await check.Users.SingleAsync(value => value.Id == self.Id);
            Assert.NotNull(deleted.DeletedAt);
            Assert.Null(deleted.Email); Assert.Null(deleted.NormalizedEmail); Assert.Null(deleted.PasswordHash);
            Assert.Null(deleted.Biography); Assert.Null(deleted.PhoneNumber);
            Assert.DoesNotContain(email, deleted.UserName!);
            Assert.False(await check.UserClaims.AnyAsync(value => value.UserId == self.Id));
            Assert.False(await check.UserTokens.AnyAsync(value => value.UserId == self.Id));
            Assert.False(await check.UserRoles.AnyAsync(value => value.UserId == self.Id));
            Assert.False(await check.ReviewHelpfulVotes.IgnoreQueryFilters().AnyAsync(value => value.VoterId == self.Id));
            Assert.True(await check.ReviewHelpfulVotes.AnyAsync(value => value.ReviewId == mine.Id && value.VoterId == other.Id));
            Assert.Null((await check.Users.SingleAsync(value => value.Id == other.Id)).DeletedAt);
            var review = await client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{mine.Id}");
            Assert.Equal("退会済みユーザー", review?.AuthorName);
            Assert.Null(review?.AuthorId); Assert.Equal(4, review?.Rating); Assert.Equal("残す本文", review?.Body); Assert.Equal(1, review?.HelpfulCount);
            var profile = await client.GetFromJsonAsync<JsonElement>($"/api/users/{self.Id}");
            Assert.True(profile.GetProperty("isDeleted").GetBoolean());
            Assert.Single(profile.EnumerateObject());
        }
        finally
        {
            // テスト専用DBに作成した行だけを片付ける。レビュー削除で票も連動削除される。
            await db.Reviews.IgnoreQueryFilters().Where(value => value.TopicId == topic.Id || value.TopicId == hidden.Id).ExecuteDeleteAsync();
            await db.Topics.IgnoreQueryFilters().Where(value => value.Id == topic.Id || value.Id == hidden.Id).ExecuteDeleteAsync();
            foreach (var id in new[] { self.Id, other.Id })
            {
                using var cleanup = app.Services.CreateScope();
                var cleanupDb = cleanup.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
                await cleanupDb.Users.Where(value => value.Id == id).ExecuteDeleteAsync();
            }
        }
    }

    private static async Task<HttpResponseMessage> SendAccountAsync(HttpClient client, HttpMethod method, string path = "", object? input = null)
    {
        using var csrf = await client.GetAsync("/api/auth/csrf");
        csrf.EnsureSuccessStatusCode();
        var body = await csrf.Content.ReadFromJsonAsync<JsonElement>();
        using var request = new HttpRequestMessage(method, "/api/mypage/account" + path) { Content = input is null ? null : JsonContent.Create(input) };
        request.Headers.Add("X-CSRF-TOKEN", body.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }
}
