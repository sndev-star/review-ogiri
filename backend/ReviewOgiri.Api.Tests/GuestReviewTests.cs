using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Reviews;
using ReviewOgiri.Api.Sharing;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

public partial class ReviewCreationTests
{
    private static async Task<HttpResponseMessage> SendGuestAsync(HttpClient client, string endpoint,
        HttpMethod? method = null, object? input = null)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, endpoint) {
            Content = JsonContent.Create(input ?? new { rating = 4, title = "ゲストのネタ", body = "本文", isGuest = true,
                authorId = "forged-author", authorName = "偽の名前" })
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }

    [Fact(DisplayName = "ゲストは同じお題へ投稿でき、一覧・詳細・共有情報・集計は投稿者なしのレビューを扱う")]
    public async Task Guest_CreateAndReadWithoutAccount()
    {
        await using var session = await Session.CreateAsync();
        using var guest = session.App.CreateClient();
        using var first = await SendGuestAsync(guest, session.Endpoint);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = (await first.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        Assert.Null(created.AuthorId);
        using var second = await SendGuestAsync(guest, session.Endpoint);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var saved = await db.Reviews.Include(review => review.Author).SingleAsync(review => review.Id == created.Id);
        Assert.Null(saved.AuthorId);
        Assert.Null(saved.Author);
        var detail = (await guest.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{created.Id}"))!;
        Assert.Equal("ゲスト", detail.AuthorName);
        Assert.Null(detail.AuthorId);
        Assert.False(detail.CanVote);
        var list = (await guest.GetFromJsonAsync<ReviewPageResponse>(session.Endpoint))!;
        Assert.Equal(2, list.TotalCount);
        Assert.All(list.Items, item => { Assert.Equal("ゲスト", item.AuthorName); Assert.Null(item.AuthorId); });
        var topic = (await guest.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{session.TopicId}"))!;
        Assert.Equal(2, topic.ReviewCount);
        Assert.Equal(4, topic.AverageRating);
        var metadata = await scope.ServiceProvider.GetRequiredService<PageMetadataService>()
            .GetAsync($"/reviews/{created.Id}", CancellationToken.None);
        Assert.Contains("ゲスト", metadata.Description);
        // ゲストの投稿はログイン後も本人の投稿にならず、会員の投稿枠も消費しない。
        Assert.Equal(HttpStatusCode.NotFound, (await session.Client.GetAsync(session.Endpoint + "/mine")).StatusCode);
        using var memberPost = await session.PostAsync(ValidInput());
        Assert.Equal(HttpStatusCode.Created, memberPost.StatusCode);
        var myPage = await session.Client.GetFromJsonAsync<JsonElement>("/api/mypage");
        Assert.Equal(1, myPage.GetProperty("reviewCount").GetInt32());
        var profile = await guest.GetFromJsonAsync<JsonElement>($"/api/users/{session.AuthorId}");
        Assert.Equal(1, profile.GetProperty("reviews").GetProperty("totalCount").GetInt32());
    }

    [Fact(DisplayName = "ゲスト投稿は編集・削除できず、投票はログインユーザーだけに許可する")]
    public async Task Guest_EnforcesManagementAndVoteBoundaries()
    {
        await using var session = await Session.CreateAsync(admin: true);
        using var guest = session.App.CreateClient();
        using var post = await SendGuestAsync(guest, session.Endpoint);
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        var endpoint = $"/api/reviews/{created.Id}";
        var input = new { rating = 2, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null };
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGuestAsync(guest, endpoint, HttpMethod.Put, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGuestAsync(guest, endpoint, HttpMethod.Delete, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await session.PutAsync(created.Id, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await session.DeleteAsync(created.Id, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGuestAsync(guest, endpoint + "/helpful", HttpMethod.Put)).StatusCode);
        using var vote = await SendGuestAsync(session.Client, endpoint + "/helpful", HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, vote.StatusCode);
        Assert.Equal(1, (await vote.Content.ReadFromJsonAsync<HelpfulVoteResponse>())!.HelpfulCount);
        // 管理者による非公開・再公開はゲストの投稿にも使える。
        using var hide = await SendGuestAsync(session.Client, $"/api/admin/reviews/{created.Id}/hide", input: new { reason = "テスト", expectedUpdatedAt = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.NoContent, hide.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(endpoint)).StatusCode);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var hiddenAt = await db.Reviews.IgnoreQueryFilters().Where(review => review.Id == created.Id).Select(review => review.HiddenAt).SingleAsync();
        using var restore = await SendGuestAsync(session.Client, $"/api/admin/reviews/{created.Id}/restore", input: new { expectedHiddenAt = hiddenAt });
        Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
        Assert.Equal(1, (await guest.GetFromJsonAsync<ReviewDetailResponse>(endpoint))!.HelpfulCount);
        await db.ReviewModerationEvents.Where(entry => entry.ReviewId == created.Id).ExecuteDeleteAsync();
    }

    [Fact(DisplayName = "ゲストにも入力検証・CSRF・お題公開条件を適用し、投稿区分の不一致では保存しない")]
    public async Task Guest_RejectsInvalidRequestsAndModeChanges()
    {
        await using var session = await Session.CreateAsync();
        using var guest = session.App.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync(session.Endpoint, new { isGuest = true, rating = 3, title = "題", body = "文" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGuestAsync(guest, session.Endpoint, input: ValidInput())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendGuestAsync(guest, session.Endpoint, input: new { isGuest = true, rating = 6, title = "題", body = "文" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendGuestAsync(session.Client, session.Endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendGuestAsync(guest, "/api/topics/2147483647/reviews")).StatusCode);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await db.Topics.Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.IsPublished, false));
        Assert.Equal(HttpStatusCode.NotFound, (await SendGuestAsync(guest, session.Endpoint)).StatusCode);
        Assert.Equal(0, await session.CountAsync());
    }

    [Fact(DisplayName = "ゲストの連続投稿を1分5回に制限し、ログイン投稿はゲストの制限に巻き込まない")]
    public async Task Guest_RateLimitsAnonymousPosts()
    {
        await using var session = await Session.CreateAsync();
        using var guest = session.App.CreateClient();
        for (var index = 0; index < 5; index++)
        {
            using var response = await SendGuestAsync(guest, session.Endpoint);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        using var rejected = await SendGuestAsync(guest, session.Endpoint);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(5, await session.CountAsync());
        using var member = await session.PostAsync(ValidInput());
        Assert.Equal(HttpStatusCode.Created, member.StatusCode);
    }
}
