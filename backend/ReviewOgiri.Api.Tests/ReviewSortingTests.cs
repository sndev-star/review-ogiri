using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Reviews;

namespace ReviewOgiri.Api.Tests;

public partial class ReviewCreationTests
{
    [Fact(DisplayName = "人気順は票数・投稿日・IDの降順でページングし、匿名化・投票状態・公開境界を維持する")]
    public async Task ReadList_PopularOrdersByVotesAndKeepsBoundaries()
    {
        // Sessionは書き込み前に5434番のreview_ogiri_testへの接続を検証する。
        await using var session = await Session.CreateAsync();
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var authors = new List<string> { session.AuthorId };
        for (var index = 1; index < 8; index++)
        {
            var email = $"sort-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "並び順テスト", EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            session.VoterIds.Add(user.Id);
            authors.Add(user.Id);
        }
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        var reviews = authors.Select((author, index) => new Review {
            TopicId = session.TopicId, AuthorId = author, Rating = index == 0 ? 1 : 5,
            Title = $"並び順{index}", Body = "本文", CreatedAt = start.AddMinutes(index < 4 ? index : -1)
        }).ToArray();
        db.Reviews.AddRange(reviews);
        await db.SaveChangesAsync();
        foreach (var (reviewIndex, voterIndexes) in new[] {
            (0, new[] { 1, 2, 3 }), (1, new[] { 0, 2 }), (2, new[] { 0, 1 }), (3, new[] { 0 })
        })
            db.ReviewHelpfulVotes.AddRange(voterIndexes.Select(index => new ReviewHelpfulVote { ReviewId = reviews[reviewIndex].Id, VoterId = authors[index] }));
        var withdrawn = await db.Users.SingleAsync(user => user.Id == authors[2]);
        withdrawn.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var anonymous = session.App.CreateClient();
        var endpoint = session.Endpoint;
        var first = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?sort=popular"))!;
        var second = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?page=2&sort=popular"))!;
        Assert.Equal(8, first.TotalCount);
        Assert.Equal(new[] { 0, 2, 1, 3, 7, 6 }.Select(index => reviews[index].Id), first.Items.Select(item => item.Id));
        Assert.Equal(new[] { reviews[5].Id, reviews[4].Id }, second.Items.Select(item => item.Id));
        Assert.Equal(new[] { 3, 2, 2, 1, 0, 0 }, first.Items.Select(item => item.HelpfulCount));
        Assert.Equal("退会済みユーザー", first.Items[1].AuthorName);
        Assert.Null(first.Items[1].AuthorId);
        Assert.All(first.Items, item => { Assert.False(item.HasVoted); Assert.False(item.CanVote); });
        var member = (await session.Client.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?sort=popular"))!;
        Assert.False(member.Items[0].CanVote);
        Assert.True(member.Items[2].HasVoted);
        Assert.True(member.Items[2].CanVote);
        var newest = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint))!;
        Assert.Equal(new[] { 3, 2, 1, 0, 7, 6 }.Select(index => reviews[index].Id), newest.Items.Select(item => item.Id));
        var explicitNewest = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?sort=newest"))!;
        Assert.Equal(newest.Items.Select(item => item.Id), explicitNewest.Items.Select(item => item.Id));

        foreach (var sort in new[] { "newest", "oldest", "popular", "least" })
        {
            var feed = (await anonymous.GetFromJsonAsync<ReviewPageResponse>("/api/reviews?sort=" + sort))!;
            Assert.Equal(20, feed.PageSize);
            var expected = sort switch
            {
                "oldest" => new[] { 4, 5, 6, 7, 0, 1, 2, 3 },
                "popular" => new[] { 0, 2, 1, 3, 7, 6, 5, 4 },
                "least" => new[] { 7, 6, 5, 4, 3, 2, 1, 0 },
                _ => new[] { 3, 2, 1, 0, 7, 6, 5, 4 }
            };
            var ids = feed.Items.Where(item => item.TopicId == session.TopicId).Select(item => item.Id);
            Assert.Equal(expected.Select(index => reviews[index].Id), ids);
        }

        // 取消で票が減った後は、再取得した順位・票数にも反映される。
        await db.ReviewHelpfulVotes.Where(vote => vote.ReviewId == reviews[0].Id && vote.VoterId != authors[1]).ExecuteDeleteAsync();
        var refreshed = (await anonymous.GetFromJsonAsync<ReviewPageResponse>(endpoint + "?sort=popular"))!;
        Assert.Equal(new[] { 2, 1, 3, 0, 7, 6 }.Select(index => reviews[index].Id), refreshed.Items.Select(item => item.Id));
        foreach (var query in new[] { "?sort=unknown", "?sort=popular&page=0" })
            Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync(endpoint + query)).StatusCode);
        await db.Topics.Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(topic => topic.IsPublished, false));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(endpoint + "?sort=popular")).StatusCode);
        await db.Topics.IgnoreQueryFilters().Where(topic => topic.Id == session.TopicId).ExecuteUpdateAsync(set => set
            .SetProperty(topic => topic.IsPublished, true).SetProperty(topic => topic.DeletedAt, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(endpoint + "?sort=popular")).StatusCode);
    }
}
