using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Reviews;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

public partial class ReviewCreationTests
{
    [Fact(DisplayName = "管理者はレビューを非公開・再公開でき、投稿枠・本文・票を保持する")]
    public async Task Moderation_HidesPublicReviewAndRestoresSameReview()
    {
        await using var admin = await Session.CreateAsync(admin: true);
        // 投稿者を先に片付け、レビューの連動削除で管理者が投じた票も消す。
        await using var owner = await Session.CreateAsync();
        using var anonymous = owner.App.CreateClient();
        var input = new { rating = 4, title = "レビュータイトル", body = "レビュー本文" };
        using var created = await owner.PostAsync(input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var review = (await created.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        var publicUrl = $"/api/reviews/{review.Id}";
        var adminUrl = $"/api/admin/reviews/{review.Id}";
        const string reason = "運営のみが確認できる理由";
        using var scope = owner.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();

        async Task<HttpStatusCode> Write(Session actor, HttpMethod method, string url, object? body = null)
        {
            using var request = new HttpRequestMessage(method, url);
            if (body is not null) request.Content = JsonContent.Create(body);
            request.Headers.Add("X-CSRF-TOKEN", await actor.GetTokenAsync());
            using var response = await actor.Client.SendAsync(request);
            return response.StatusCode;
        }

        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/reviews")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.GetAsync(adminUrl)).StatusCode);
            var hide = new { reason, expectedUpdatedAt = (DateTimeOffset?)null };
            Assert.Equal(HttpStatusCode.Forbidden, await Write(owner, HttpMethod.Post, adminUrl + "/hide", hide));
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.Client.PostAsJsonAsync(adminUrl + "/hide", hide)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, await Write(admin, HttpMethod.Post, adminUrl + "/hide",
                new { reason = " ", expectedUpdatedAt = (DateTimeOffset?)null }));
            Assert.Equal(HttpStatusCode.OK, await Write(admin, HttpMethod.Put, publicUrl + "/helpful"));
            Assert.Equal(HttpStatusCode.NoContent, await Write(admin, HttpMethod.Post, adminUrl + "/hide", hide));
            Assert.Equal(HttpStatusCode.Conflict, await Write(admin, HttpMethod.Post, adminUrl + "/hide", hide));

            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(publicUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.GetAsync(publicUrl)).StatusCode);
            Assert.Empty((await anonymous.GetFromJsonAsync<ReviewPageResponse>(owner.Endpoint))!.Items);
            var topicUrl = $"/api/topics/{owner.TopicId}";
            var topic = (await anonymous.GetFromJsonAsync<TopicDetailResponse>(topicUrl))!;
            Assert.Equal(0, topic.ReviewCount);
            Assert.Null(topic.AverageRating);
            var mine = await owner.Client.GetFromJsonAsync<JsonElement>(owner.Endpoint + "/mine");
            Assert.True(mine.GetProperty("isHidden").GetBoolean());
            Assert.False(mine.TryGetProperty("reason", out _));
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(input)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsync(review.Id,
                new { input.rating, input.title, input.body, expectedUpdatedAt = (DateTimeOffset?)null })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync(review.Id,
                new { expectedUpdatedAt = (DateTimeOffset?)null })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, await Write(admin, HttpMethod.Delete, publicUrl + "/helpful"));

            var hidden = (await admin.Client.GetFromJsonAsync<HiddenReviewDetail>(adminUrl))!;
            Assert.Equal(reason, hidden.Reason);
            Assert.Equal(input.body, hidden.Body);
            Assert.Contains((await admin.Client.GetFromJsonAsync<HiddenReviewPage>("/api/admin/reviews"))!.Items,
                item => item.Id == review.Id && item.Reason == reason);
            var restore = new { expectedHiddenAt = hidden.HiddenAt };
            var topics = db.Topics.IgnoreQueryFilters().Where(value => value.Id == owner.TopicId);
            await topics.ExecuteUpdateAsync(set => set.SetProperty(value => value.IsPublished, false));
            Assert.False((await admin.Client.GetFromJsonAsync<HiddenReviewDetail>(adminUrl))!.CanRestore);
            Assert.Equal(HttpStatusCode.Conflict, await Write(admin, HttpMethod.Post, adminUrl + "/restore", restore));
            await topics.ExecuteUpdateAsync(set => set.SetProperty(value => value.IsPublished, true));
            Assert.Equal(HttpStatusCode.NoContent, await Write(admin, HttpMethod.Post, adminUrl + "/restore", restore));
            Assert.Equal(HttpStatusCode.Conflict, await Write(admin, HttpMethod.Post, adminUrl + "/restore", restore));

            var restored = (await anonymous.GetFromJsonAsync<ReviewDetailResponse>(publicUrl))!;
            Assert.Equal(review.Id, restored.Id);
            Assert.Equal(input.body, restored.Body);
            Assert.Equal(1, restored.HelpfulCount);
            Assert.Equal(1, (await anonymous.GetFromJsonAsync<TopicDetailResponse>(topicUrl))!.ReviewCount);
            var history = await db.ReviewModerationEvents.Where(value => value.ReviewId == review.Id)
                .OrderBy(value => value.Id).ToArrayAsync();
            Assert.Collection(history, hiddenEvent => Assert.Equal(reason, hiddenEvent.Reason),
                restoredEvent => Assert.Null(restoredEvent.Reason));
            Assert.All(history, entry => Assert.Equal(admin.AuthorId, entry.AdminId));
        }
        finally
        {
            await db.ReviewModerationEvents.Where(entry => entry.ReviewId == review.Id).ExecuteDeleteAsync();
        }
    }
}
