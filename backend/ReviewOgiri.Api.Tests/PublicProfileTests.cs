using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

public partial class ReviewCreationTests
{
    [Fact(DisplayName = "公開プロフィールは10件ずつ新着順で返し、非公開・削除済み・他人の投稿と認証情報を除外する")]
    public async Task PublicProfile_ReturnsPublicReviewsAndCounts()
    {
        // Sessionは接続先が127.0.0.1:5434/review_ogiri_testであることを検証してから作成する。
        await using var session = await Session.CreateAsync();
        await using var other = await Session.CreateAsync();
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var topics = Enumerable.Range(0, 13).Select(index => new Topic {
            Name = $"プロフィール-{Guid.NewGuid():N}", ImageBlobName = "test", IsPublished = index != 11,
            DeletedAt = index == 12 ? DateTimeOffset.UtcNow : null
        }).ToArray();
        try
        {
            db.Topics.AddRange(topics);
            await db.SaveChangesAsync();
            var now = DateTimeOffset.UtcNow;
            var reviews = topics.Select((topic, index) => new Review {
                TopicId = topic.Id, AuthorId = session.AuthorId, Rating = index % 5 + 1,
                Title = $"プロフィールレビュー{index}", Body = "本文\n2行目", CreatedAt = now
            }).ToArray();
            db.Reviews.AddRange(reviews);
            db.Reviews.Add(new Review { TopicId = session.TopicId, AuthorId = other.AuthorId, Rating = 1, Title = "他人", Body = "他人の本文" });
            await db.SaveChangesAsync();
            db.ReviewHelpfulVotes.Add(new ReviewHelpfulVote { ReviewId = reviews[10].Id, VoterId = other.AuthorId });
            var author = await db.Users.SingleAsync(user => user.Id == session.AuthorId);
            author.Biography = "公開の紹介\n2行目";
            await db.SaveChangesAsync();

            using var anonymous = session.App.CreateClient();
            var endpoint = $"/api/users/{session.AuthorId}";
            using var response = await anonymous.GetAsync(endpoint);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var first = (await response.Content.ReadFromJsonAsync<PublicProfileResponse>())!;
            Assert.False(first.IsDeleted);
            Assert.Equal(author.DisplayName, first.DisplayName);
            Assert.Equal(author.Biography, first.Biography);
            Assert.Equal(11, first.Reviews.TotalCount);
            Assert.Equal(10, first.Reviews.PageSize);
            Assert.Equal(reviews.Take(11).Reverse().Take(10).Select(review => review.Id), first.Reviews.Items.Select(review => review.Id));
            var latest = first.Reviews.Items[0];
            Assert.Equal(topics[10].Name, latest.TopicName);
            Assert.Equal($"/api/topics/{topics[10].Id}/image", latest.ImageUrl);
            Assert.Equal(1, latest.HelpfulCount);
            Assert.Equal("本文\n2行目", latest.Body);
            var second = (await anonymous.GetFromJsonAsync<PublicProfileResponse>(endpoint + "?page=2"))!;
            Assert.Equal(reviews[0].Id, Assert.Single(second.Reviews.Items).Id);
            Assert.Empty((await anonymous.GetFromJsonAsync<PublicProfileResponse>(endpoint + "?page=3"))!.Reviews.Items);
            var mine = (await session.Client.GetFromJsonAsync<MyPageResponse>("/api/mypage"))!;
            Assert.Equal(mine.ReviewCount, first.Reviews.TotalCount);
            foreach (var client in new[] { anonymous, session.Client, other.Client })
                Assert.Equal(11, (await client.GetFromJsonAsync<PublicProfileResponse>(endpoint))!.Reviews.TotalCount);
            var json = await response.Content.ReadAsStringAsync();
            foreach (var field in new[] { "email", "password", "securityStamp", "userName", "hasVoted", "canVote" })
                Assert.DoesNotContain(field, json, StringComparison.OrdinalIgnoreCase);

            // 公開状態とプロフィール更新を再取得に反映する。
            topics[10].IsPublished = false;
            author.DisplayName = "更新した名前";
            author.Biography = null;
            await db.SaveChangesAsync();
            var refreshed = (await anonymous.GetFromJsonAsync<PublicProfileResponse>(endpoint))!;
            Assert.Equal(10, refreshed.Reviews.TotalCount);
            Assert.Equal("更新した名前", refreshed.DisplayName);
            Assert.Null(refreshed.Biography);
            foreach (var page in new[] { "0", "-1", "2147483647", "invalid" })
                Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync(endpoint + "?page=" + page)).StatusCode);
        }
        finally
        {
            // このテスト専用のお題とレビューだけを片付ける。票はレビュー削除に連動する。
            var ids = topics.Select(topic => topic.Id).ToArray();
            await db.Reviews.IgnoreQueryFilters().Where(review => ids.Contains(review.TopicId)
                || (review.TopicId == session.TopicId && review.AuthorId == other.AuthorId)).ExecuteDeleteAsync();
            await db.Topics.IgnoreQueryFilters().Where(topic => ids.Contains(topic.Id)).ExecuteDeleteAsync();
        }
    }

    [Fact(DisplayName = "投稿0件・退会済み・存在しないプロフィールを区別し、退会前の情報を公開しない")]
    public async Task PublicProfile_DistinguishesEmptyDeletedAndMissing()
    {
        await using var session = await Session.CreateAsync();
        using var anonymous = session.App.CreateClient();
        var endpoint = $"/api/users/{session.AuthorId}";
        var empty = (await anonymous.GetFromJsonAsync<PublicProfileResponse>(endpoint))!;
        Assert.Equal(0, empty.Reviews.TotalCount);
        Assert.Empty(empty.Reviews.Items);
        using var post = await session.PostAsync(ValidInput());
        post.EnsureSuccessStatusCode();
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await db.Users.Where(user => user.Id == session.AuthorId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.DeletedAt, DateTimeOffset.UtcNow));
        using var response = await anonymous.GetAsync(endpoint);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var retired = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(retired.GetProperty("isDeleted").GetBoolean());
        Assert.Single(retired.EnumerateObject());
        Assert.Equal(1, await session.CountAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/users/missing-{Guid.NewGuid():N}")).StatusCode);
    }
}
