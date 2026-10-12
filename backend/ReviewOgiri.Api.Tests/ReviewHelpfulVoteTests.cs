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

public partial class ReviewCreationTests
{
    [Theory(DisplayName = "一般ユーザーと管理者は他人のレビューに投票・取消でき、再送と再投票にも対応する")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HelpfulVote_SetsStateIdempotentlyAndReturnsViewerState(bool admin)
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (client, voterId) = await LoginVoterAsync(session, admin);
        using var voterClient = client;
        using var anonymous = session.App.CreateClient();
        var token = await VoteTokenAsync(client);
        Assert.Equal(new HelpfulVoteResponse(1, true), await SuccessfulVoteAsync(client, id, true, token));
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var original = await db.ReviewHelpfulVotes.AsNoTracking().SingleAsync(value => value.ReviewId == id);
        Assert.Equal(voterId, original.VoterId);
        Assert.Equal(new HelpfulVoteResponse(1, true), await SuccessfulVoteAsync(client, id, true, token));
        var unchanged = await db.ReviewHelpfulVotes.AsNoTracking().SingleAsync(value => value.ReviewId == id);
        Assert.Equal(original.Id, unchanged.Id);
        Assert.Equal(original.CreatedAt, unchanged.CreatedAt);
        foreach (var viewer in new[] { client, session.Client, anonymous })
        {
            using var response = await viewer.GetAsync($"/api/reviews/{id}");
            Assert.True(response.Headers.CacheControl?.NoStore);
            var detail = (await response.Content.ReadFromJsonAsync<ReviewDetailResponse>())!;
            Assert.Equal(1, detail.HelpfulCount);
            Assert.Equal(viewer == client, detail.HasVoted);
            Assert.Equal(viewer == client, detail.CanVote);
            var page = (await viewer.GetFromJsonAsync<ReviewPageResponse>(session.Endpoint))!;
            var item = Assert.Single(page.Items);
            Assert.Equal(detail.HelpfulCount, item.HelpfulCount);
            Assert.Equal(detail.HasVoted, item.HasVoted);
            Assert.Equal(detail.CanVote, item.CanVote);
            var json = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(voterId, json);
            Assert.DoesNotContain("voterId", json);
        }
        using var edit = await session.PutAsync(id, new { rating = 5, title = "編集", body = "編集", expectedUpdatedAt = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
        Assert.Equal(1, (await client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!.HelpfulCount);
        Assert.Equal(new HelpfulVoteResponse(0, false), await SuccessfulVoteAsync(client, id, false, token));
        Assert.Equal(new HelpfulVoteResponse(0, false), await SuccessfulVoteAsync(client, id, false, token));
        Assert.Equal(new HelpfulVoteResponse(1, true), await SuccessfulVoteAsync(client, id, true, token));
        Assert.True((await db.ReviewHelpfulVotes.AsNoTracking().SingleAsync(value => value.ReviewId == id)).Id > original.Id);
        using var deletion = await session.DeleteAsync(id, new { expectedUpdatedAt = (await client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!.UpdatedAt });
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.False(await db.ReviewHelpfulVotes.IgnoreQueryFilters().AnyAsync(value => value.ReviewId == id));
    }

    [Theory(DisplayName = "管理者も自分のレビューには投票・取消できない")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HelpfulVote_RejectsOwnReview(bool admin)
    {
        await using var session = await Session.CreateAsync(admin);
        var id = await CreateReviewAsync(session);
        var token = await session.GetTokenAsync();
        foreach (var voted in new[] { true, false })
        {
            using var response = await SendVoteAsync(session.Client, id, voted, token);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact(DisplayName = "投票と取消は未認証・CSRF不備・Cookie発行後の退会と未確認を拒否する")]
    public async Task HelpfulVote_RejectsInvalidAuthenticationAndCsrf()
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (client, voterId) = await LoginVoterAsync(session);
        using var voterClient = client;
        using var anonymous = session.App.CreateClient();
        var token = await VoteTokenAsync(client);
        foreach (var voted in new[] { true, false })
        {
            using var unauthenticated = await SendVoteAsync(anonymous, id, voted, await VoteTokenAsync(anonymous));
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
            using var missing = await SendVoteAsync(client, id, voted, null);
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            using var invalid = await SendVoteAsync(client, id, voted, "invalid");
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        await SuccessfulVoteAsync(client, id, true, token);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        foreach (var withdrawn in new[] { true, false })
        {
            await db.Users.Where(user => user.Id == voterId).ExecuteUpdateAsync(set => set
                .SetProperty(user => user.DeletedAt, withdrawn ? DateTimeOffset.UtcNow : (DateTimeOffset?)null)
                .SetProperty(user => user.EmailConfirmed, withdrawn));
            foreach (var voted in new[] { true, false })
            {
                using var response = await SendVoteAsync(client, id, voted, token);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
            var detail = (await client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!;
            Assert.False(detail.HasVoted);
            Assert.False(detail.CanVote);
            Assert.Equal(1, detail.HelpfulCount);
            var item = Assert.Single((await client.GetFromJsonAsync<ReviewPageResponse>(session.Endpoint))!.Items);
            Assert.False(item.HasVoted);
            Assert.False(item.CanVote);
        }
    }

    [Fact(DisplayName = "取消は本人の票だけを削除し、送信された投票者IDは使用しない")]
    public async Task HelpfulVote_OnlyChangesAuthenticatedUsersVote()
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (first, firstId) = await LoginVoterAsync(session);
        var (second, secondId) = await LoginVoterAsync(session);
        using var firstClient = first;
        using var secondClient = second;
        var firstToken = await VoteTokenAsync(first);
        var secondToken = await VoteTokenAsync(second);
        await SuccessfulVoteAsync(second, id, true, secondToken);
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/reviews/{id}/helpful") {
            Content = JsonContent.Create(new { voterId = session.AuthorId }) };
        request.Headers.Add("X-CSRF-TOKEN", firstToken);
        using var response = await first.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new HelpfulVoteResponse(1, false), await SuccessfulVoteAsync(first, id, false, firstToken));
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var vote = await db.ReviewHelpfulVotes.SingleAsync(value => value.ReviewId == id);
        Assert.Equal(secondId, vote.VoterId);
        Assert.NotEqual(firstId, vote.VoterId);
        Assert.True((await second.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!.HasVoted);
    }

    [Fact(DisplayName = "非公開・削除済み・存在しないレビューには投票も取消もできず、再公開では票を保持する")]
    public async Task HelpfulVote_RejectsUnavailableReviews()
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (client, _) = await LoginVoterAsync(session);
        using var voterClient = client;
        var token = await VoteTokenAsync(client);
        await SuccessfulVoteAsync(client, id, true, token);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await db.Topics.Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.IsPublished, false));
        await AssertVoteNotFoundAsync(client, id, token);
        await db.Topics.IgnoreQueryFilters().Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.IsPublished, true));
        Assert.True((await client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!.HasVoted);
        await db.Topics.Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.DeletedAt, DateTimeOffset.UtcNow));
        await AssertVoteNotFoundAsync(client, id, token);
        await AssertVoteNotFoundAsync(client, int.MaxValue, token);
        Assert.Equal(1, await db.ReviewHelpfulVotes.IgnoreQueryFilters().CountAsync(value => value.ReviewId == id));
        await db.Topics.IgnoreQueryFilters().Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.DeletedAt, (DateTimeOffset?)null));
        await db.Reviews.Where(review => review.Id == id).ExecuteDeleteAsync();
        await AssertVoteNotFoundAsync(client, id, token);
    }

    [Fact(DisplayName = "同時投票は1票だけ保存し、同時取消と投票は成功応答に対応した状態を保存する")]
    public async Task HelpfulVote_SerializesConcurrentRequests()
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (client, _) = await LoginVoterAsync(session);
        using var voterClient = client;
        var token = await VoteTokenAsync(client);
        var repeated = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SuccessfulVoteAsync(client, id, true, token)));
        Assert.All(repeated, result => Assert.Equal(new HelpfulVoteResponse(1, true), result));
        var mixed = await Task.WhenAll(SuccessfulVoteAsync(client, id, false, token), SuccessfulVoteAsync(client, id, true, token));
        Assert.Equal(new HelpfulVoteResponse(0, false), mixed[0]);
        Assert.Equal(new HelpfulVoteResponse(1, true), mixed[1]);
        var detail = (await client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!;
        Assert.Equal(detail.HasVoted ? 1 : 0, detail.HelpfulCount);
    }

    [Theory(DisplayName = "非公開化・お題削除が先にロックした場合は待機中の投票・取消を拒否する")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HelpfulVote_WaitsForTopicAndRejectsAfterHiding(bool delete)
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (client, _) = await LoginVoterAsync(session);
        using var voterClient = client;
        var token = await VoteTokenAsync(client);
        await SuccessfulVoteAsync(client, id, true, token);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Topics.FromSqlInterpolated($"SELECT * FROM \"Topics\" WHERE \"Id\" = {session.TopicId} FOR UPDATE").ToListAsync();
        var voting = SendVoteAsync(client, id, true, token);
        var cancelling = SendVoteAsync(client, id, false, token);
        await WaitForBlockedVotesAsync(db, 2);
        if (delete)
            await db.Topics.Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.DeletedAt, DateTimeOffset.UtcNow));
        else
            await db.Topics.Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.IsPublished, false));
        await transaction.CommitAsync();
        using var voted = await voting;
        using var cancelled = await cancelling;
        Assert.Equal(HttpStatusCode.NotFound, voted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, cancelled.StatusCode);
        Assert.Equal(1, await db.ReviewHelpfulVotes.IgnoreQueryFilters().CountAsync(vote => vote.ReviewId == id));
    }

    [Fact(DisplayName = "レビュー削除が先にロックした場合は待機中の投票を404にし、孤立した票を残さない")]
    public async Task HelpfulVote_WaitsForReviewDeletion()
    {
        await using var session = await Session.CreateAsync();
        var id = await CreateReviewAsync(session);
        var (client, _) = await LoginVoterAsync(session);
        using var voterClient = client;
        var token = await VoteTokenAsync(client);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Reviews.FromSqlInterpolated($"SELECT * FROM \"Reviews\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync();
        var voting = SendVoteAsync(client, id, true, token);
        await WaitForBlockedVotesAsync(db, 1);
        await db.Reviews.Where(review => review.Id == id).ExecuteDeleteAsync();
        await transaction.CommitAsync();
        using var response = await voting;
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(await db.ReviewHelpfulVotes.IgnoreQueryFilters().AnyAsync(vote => vote.ReviewId == id));
    }

    private static async Task WaitForBlockedVotesAsync(ReviewOgiriDbContext db, int count)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_stat_clear_snapshot()", timeout.Token);
            var blocked = await db.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM pg_stat_activity WHERE pg_backend_pid() = ANY(pg_blocking_pids(pid))").SingleAsync(timeout.Token);
            if (blocked >= count) return;
            await Task.Delay(25, timeout.Token);
        }
    }

    private static async Task<int> CreateReviewAsync(Session session)
    {
        using var response = await session.PostAsync(new { rating = 3, title = "投票対象", body = "本文" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedReviewResponse>())!.Id;
    }

    private static async Task<(HttpClient Client, string Id)> LoginVoterAsync(Session session, bool admin = false)
    {
        using var scope = session.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"voter-{Guid.NewGuid():N}@example.test";
        const string password = "test-voter-password";
        var user = new ApplicationUser { Email = email, UserName = email, DisplayName = "投票テスト", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        session.VoterIds.Add(user.Id);
        if (admin) Assert.True((await users.AddToRoleAsync(user, AuthorizationPolicies.AdminRole)).Succeeded);
        var client = session.App.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password }) };
        request.Headers.Add("X-CSRF-TOKEN", await VoteTokenAsync(client));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (client, user.Id);
    }

    private static async Task<string> VoteTokenAsync(HttpClient client)
        => (await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString()!;

    private static async Task<HttpResponseMessage> SendVoteAsync(HttpClient client, int id, bool voted, string? token)
    {
        using var request = new HttpRequestMessage(voted ? HttpMethod.Put : HttpMethod.Delete, $"/api/reviews/{id}/helpful");
        if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }

    private static async Task<HelpfulVoteResponse> SuccessfulVoteAsync(HttpClient client, int id, bool voted, string token)
    {
        using var response = await SendVoteAsync(client, id, voted, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HelpfulVoteResponse>())!;
    }

    private static async Task AssertVoteNotFoundAsync(HttpClient client, int id, string token)
    {
        foreach (var voted in new[] { true, false })
        {
            using var response = await SendVoteAsync(client, id, voted, token);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
