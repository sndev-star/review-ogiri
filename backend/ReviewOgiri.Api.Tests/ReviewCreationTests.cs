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
public partial class ReviewCreationTests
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

    [Fact(DisplayName = "ゲスト指定のない未ログイン投稿・CSRF不備・Cookie発行後の退会や未確認状態では投稿を拒否する")]
    public async Task Create_EnforcesAuthenticationAndCsrf()
    {
        await using var session = await Session.CreateAsync();
        using var anonymous = session.App.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest,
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
        Assert.Equal(session.AuthorId, detail.AuthorId);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var author = await db.Users.SingleAsync(user => user.Id == session.AuthorId);
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var response = await anonymous.GetAsync($"/api/reviews/{created.Id}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("退会済みユーザー", json.RootElement.GetProperty("authorName").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("authorId").ValueKind);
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
            Assert.Null(first.Items[0].AuthorId);
            Assert.Equal(sessions[5].AuthorId, first.Items[1].AuthorId);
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

    [Theory(DisplayName = "本人はレビューを編集でき、投稿日・投稿者・お題を保持し、集計も更新される")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_PreservesIdentityAndUpdatesContent(bool admin)
    {
        await using var session = await Session.CreateAsync(admin);
        using var post = await session.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        using var update = await session.PutAsync(created.Id, new {
            rating = 5, title = " 改訂版 ", body = " 本文\n続き ", expectedUpdatedAt = (DateTimeOffset?)null,
            authorId = "another", topicId = int.MaxValue, createdAt = DateTimeOffset.MinValue
        });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        var detail = (await session.Client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{created.Id}"))!;
        Assert.Equal("改訂版", detail.Title);
        Assert.Equal("本文\n続き", detail.Body);
        Assert.Equal(5, detail.Rating);
        Assert.Equal(created.CreatedAt, detail.CreatedAt);
        Assert.NotNull(detail.UpdatedAt);
        Assert.Equal(created.TopicId, detail.TopicId);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        Assert.Equal(session.AuthorId, (await db.Reviews.SingleAsync(review => review.Id == created.Id)).AuthorId);
        var topic = (await session.Client.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{session.TopicId}"))!;
        Assert.Equal(5d, topic.AverageRating);
        Assert.Equal(1, topic.ReviewCount);
        // DBから読んだ精度の更新日時を再送し、2回目も保存できることを確認する。
        using var second = await session.PutAsync(created.Id, new { rating = 4, title = "再改訂", body = "本文", expectedUpdatedAt = detail.UpdatedAt?.ToOffset(TimeSpan.FromHours(9)) });
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }

    [Fact(DisplayName = "編集は未認証・CSRF不備・他人の投稿・退会・未確認・非公開を拒否する")]
    public async Task Update_EnforcesOwnershipAndPublication()
    {
        await using var owner = await Session.CreateAsync();
        await using var otherAdmin = await Session.CreateAsync(admin: true);
        using var post = await owner.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        var input = new { rating = 5, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null };
        var endpoint = $"/api/reviews/{created.Id}";
        using var anonymous = owner.App.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(endpoint, input)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.PutAsJsonAsync(endpoint, input)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsync(created.Id, input, "invalid-csrf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherAdmin.PutAsync(created.Id, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsync(int.MaxValue, input)).StatusCode);
        using var scope = owner.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var author = await db.Users.SingleAsync(user => user.Id == owner.AuthorId);
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.PutAsync(created.Id, input)).StatusCode);
        author.DeletedAt = null; author.EmailConfirmed = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.PutAsync(created.Id, input)).StatusCode);
        author.EmailConfirmed = true;
        var topic = await db.Topics.SingleAsync(value => value.Id == owner.TopicId);
        topic.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsync(created.Id, input)).StatusCode);
        var unchanged = await db.Reviews.IgnoreQueryFilters().SingleAsync(review => review.Id == created.Id);
        Assert.Equal("タイトル", unchanged.Title);
        Assert.Null(unchanged.UpdatedAt);
    }

    [Fact(DisplayName = "編集の不正入力は保存せず、空白除去後の文字数上限を受け付ける")]
    public async Task Update_ValidatesInput()
    {
        await using var session = await Session.CreateAsync();
        using var post = await session.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        foreach (var input in new object[] {
            new {}, new { rating = 3, title = "変更", body = "変更" },
            new { rating = 1.5, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null },
            new { rating = 6, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null },
            new { rating = 3, title = "　 \n", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null },
            new { rating = 3, title = new string('あ', 51), body = "変更", expectedUpdatedAt = (DateTimeOffset?)null },
            new { rating = 3, title = "変更", body = "　 \n", expectedUpdatedAt = (DateTimeOffset?)null },
            new { rating = 3, title = "変更", body = new string('あ', 3001), expectedUpdatedAt = (DateTimeOffset?)null }
        }) Assert.Equal(HttpStatusCode.BadRequest, (await session.PutAsync(created.Id, input)).StatusCode);
        var unchanged = (await session.Client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{created.Id}"))!;
        Assert.Equal(created.Title, unchanged.Title);
        Assert.Null(unchanged.UpdatedAt);
        using var valid = await session.PutAsync(created.Id, new {
            rating = 1, title = " " + new string('あ', 50) + " ", body = " " + new string('い', 3000) + " ", expectedUpdatedAt = (DateTimeOffset?)null
        });
        Assert.Equal(HttpStatusCode.NoContent, valid.StatusCode);
    }

    [Fact(DisplayName = "同時編集と古い更新日時での保存は409で既存内容を上書きしない")]
    public async Task Update_RejectsStaleAndConcurrentEdits()
    {
        await using var session = await Session.CreateAsync();
        using var post = await session.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        var token = await session.GetTokenAsync();
        var input = new { rating = 5, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null };
        var results = await Task.WhenAll(session.PutAsync(created.Id, input, token), session.PutAsync(created.Id, input, token));
        try {
            Assert.Single(results, result => result.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict);
        } finally { foreach (var result in results) result.Dispose(); }
        Assert.Equal(HttpStatusCode.Conflict, (await session.PutAsync(created.Id, new { rating = 1, title = "上書き", body = "上書き", expectedUpdatedAt = (DateTimeOffset?)null })).StatusCode);
        var detail = (await session.Client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{created.Id}"))!;
        Assert.Equal("変更", detail.Title);
        Assert.Equal(created.CreatedAt, detail.CreatedAt);
    }

    [Theory(DisplayName = "本人はレビューを削除でき、閲覧・集計・本人確認から除外されて再投稿できる")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_RemovesReviewAndAllowsReposting(bool admin)
    {
        await using var session = await Session.CreateAsync(admin);
        using var post = await session.PostAsync(ValidInput());
        var created = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        using var deletion = await session.DeleteAsync(created.Id, new { expectedUpdatedAt = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.Equal(0, await session.CountAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await session.Client.GetAsync($"/api/reviews/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await session.Client.GetAsync(session.Endpoint + "/mine")).StatusCode);
        using var topic = JsonDocument.Parse(await session.Client.GetStringAsync($"/api/topics/{session.TopicId}"));
        Assert.Equal(0, topic.RootElement.GetProperty("reviewCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, topic.RootElement.GetProperty("averageRating").ValueKind);
        using var list = JsonDocument.Parse(await session.Client.GetStringAsync(session.Endpoint));
        Assert.Equal(0, list.RootElement.GetProperty("totalCount").GetInt32());
        using var again = await session.PostAsync(ValidInput());
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.NotEqual(created.Id, (await again.Content.ReadFromJsonAsync<CreatedReviewResponse>())!.Id);
    }

    [Fact(DisplayName = "削除は未認証・CSRF不備・他人の投稿・退会・未確認を拒否する")]
    public async Task Delete_EnforcesAuthenticationAndOwnership()
    {
        await using var owner = await Session.CreateAsync();
        await using var other = await Session.CreateAsync();
        await using var otherAdmin = await Session.CreateAsync(admin: true);
        using var post = await owner.PostAsync(ValidInput());
        var id = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!.Id;
        var input = new { expectedUpdatedAt = (DateTimeOffset?)null };
        using var anonymous = owner.App.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/reviews/{id}")).StatusCode);
        using var noCsrf = new HttpRequestMessage(HttpMethod.Delete, $"/api/reviews/{id}") { Content = JsonContent.Create(input) };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(noCsrf)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.DeleteAsync(id, input, "invalid-csrf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync(id, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherAdmin.DeleteAsync(id, input)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.DeleteAsync(id, new {})).StatusCode);
        using var scope = owner.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var author = await db.Users.SingleAsync(value => value.Id == owner.AuthorId);
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.DeleteAsync(id, input)).StatusCode);
        author.DeletedAt = null; author.EmailConfirmed = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.DeleteAsync(id, input)).StatusCode);
        Assert.Equal(1, await owner.CountAsync());
    }

    [Fact(DisplayName = "存在しない・非公開・削除済みのお題のレビューは削除しない")]
    public async Task Delete_RejectsHiddenAndMissingReviews()
    {
        await using var session = await Session.CreateAsync();
        using var post = await session.PostAsync(ValidInput());
        var id = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!.Id;
        var input = new { expectedUpdatedAt = (DateTimeOffset?)null };
        Assert.Equal(HttpStatusCode.NotFound, (await session.DeleteAsync(int.MaxValue, input)).StatusCode);
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await db.Topics.Where(value => value.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(value => value.IsPublished, false));
        Assert.Equal(HttpStatusCode.NotFound, (await session.DeleteAsync(id, input)).StatusCode);
        await db.Topics.IgnoreQueryFilters().Where(value => value.Id == session.TopicId).ExecuteUpdateAsync(set => set
            .SetProperty(value => value.IsPublished, true).SetProperty(value => value.DeletedAt, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.NotFound, (await session.DeleteAsync(id, input)).StatusCode);
        Assert.Equal(1, await session.CountAsync());
    }

    [Fact(DisplayName = "編集後の古い画面からの削除を拒否し、最新の更新日時なら削除できる")]
    public async Task Delete_RejectsStaleVersion()
    {
        await using var session = await Session.CreateAsync();
        using var post = await session.PostAsync(ValidInput());
        var id = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!.Id;
        Assert.Equal(HttpStatusCode.NoContent, (await session.PutAsync(id, new { rating = 5, title = "更新後", body = "本文", expectedUpdatedAt = (DateTimeOffset?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await session.DeleteAsync(id, new { expectedUpdatedAt = (DateTimeOffset?)null })).StatusCode);
        var detail = (await session.Client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{id}"))!;
        Assert.Equal("更新後", detail.Title);
        Assert.Equal(HttpStatusCode.NoContent, (await session.DeleteAsync(id, new { expectedUpdatedAt = detail.UpdatedAt })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await session.DeleteAsync(id, new { expectedUpdatedAt = detail.UpdatedAt })).StatusCode);
    }

    [Fact(DisplayName = "同時編集と削除は両方成功せず、保存済みの変更を古い画面から削除しない")]
    public async Task Delete_SerializesWithConcurrentEditing()
    {
        await using var session = await Session.CreateAsync();
        using var post = await session.PostAsync(ValidInput());
        var id = (await post.Content.ReadFromJsonAsync<CreatedReviewResponse>())!.Id;
        var token = await session.GetTokenAsync();
        var results = await Task.WhenAll(
            session.PutAsync(id, new { rating = 5, title = "更新後", body = "本文", expectedUpdatedAt = (DateTimeOffset?)null }, token),
            session.DeleteAsync(id, new { expectedUpdatedAt = (DateTimeOffset?)null }, token));
        try {
            Assert.Single(results, value => value.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(results, value => value.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound);
            Assert.Equal(results[0].StatusCode == HttpStatusCode.NoContent ? 1 : 0, await session.CountAsync());
        } finally { foreach (var result in results) result.Dispose(); }
    }

    private static object ValidInput() => new { rating = 3, title = "タイトル", body = "本文" };

    [Theory(DisplayName = "非公開のお題は投稿者本人と管理者にもレビューを非表示にし保存を拒否、再公開で復帰する")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publication_HidesReviewsAndRejectsWrites_ThenRestores(bool admin)
    {
        await using var session = await Session.CreateAsync(admin);
        using var createdResponse = await session.PostAsync(new { rating = 4, title = "維持するタイトル", body = "維持する本文" });
        var created = (await createdResponse.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var originalTopic = await db.Topics.AsNoTracking().SingleAsync(value => value.Id == session.TopicId);
        await db.Topics.Where(value => value.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(value => value.IsPublished, false));
        using var anonymous = session.App.CreateClient();
        foreach (var client in new[] { session.Client, anonymous })
        {
            foreach (var url in new[] { $"/api/topics/{session.TopicId}", $"/api/topics/{session.TopicId}/image",
                session.Endpoint, $"/api/reviews/{created.Id}" })
            {
                using var hidden = await client.GetAsync(url);
                Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            }
        }
        using var mine = await session.Client.GetAsync(session.Endpoint + "/mine");
        Assert.Equal(HttpStatusCode.NotFound, mine.StatusCode);
        using var edit = await session.PutAsync(created.Id, new { rating = 1, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        using var post = await session.PostAsync(new { rating = 3, title = "新規", body = "新規" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        var stored = await db.Reviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(value => value.Id == created.Id);
        Assert.Equal(created.Body, stored.Body);
        Assert.Equal(created.CreatedAt, stored.CreatedAt);
        Assert.Null(stored.UpdatedAt);
        Assert.Equal(1, await session.CountAsync());
        var hiddenTopic = await db.Topics.IgnoreQueryFilters().AsNoTracking().SingleAsync(value => value.Id == session.TopicId);
        Assert.Equal(originalTopic.CreatedAt, hiddenTopic.CreatedAt);
        Assert.Equal(originalTopic.ImageBlobName, hiddenTopic.ImageBlobName);
        using var management = await session.Client.GetAsync($"/api/admin/topics/{session.TopicId}");
        Assert.Equal(admin ? HttpStatusCode.OK : HttpStatusCode.Forbidden, management.StatusCode);
        await db.Topics.IgnoreQueryFilters().Where(value => value.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(value => value.IsPublished, true));
        var detail = (await session.Client.GetFromJsonAsync<ReviewDetailResponse>($"/api/reviews/{created.Id}"))!;
        Assert.Equal(created.Body, detail.Body);
        var topic = (await anonymous.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{session.TopicId}"))!;
        Assert.Equal(4, topic.AverageRating);
        Assert.Equal(1, topic.ReviewCount);
    }

    [Theory(DisplayName = "非公開化・論理削除が先にロックした場合は待機中のレビュー投稿と編集を保存しない")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publication_ConcurrentWritesWaitAndRejectAfterHiding(bool delete)
    {
        await using var session = await Session.CreateAsync();
        using var create = await session.PostAsync(new { rating = 3, title = "元のタイトル", body = "元の本文" });
        var review = (await create.Content.ReadFromJsonAsync<CreatedReviewResponse>())!;
        var token = await session.GetTokenAsync();
        using var scope = session.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // 管理者の非公開化・削除と同じ行ロックを保持し、両リクエストが実際に待機したことをDBで確認する。
        await db.Topics.FromSqlInterpolated($"SELECT * FROM \"Topics\" WHERE \"Id\" = {session.TopicId} FOR UPDATE").ToListAsync();
        var posting = session.PostAsync(new { rating = 5, title = "追加", body = "追加" }, token);
        var editing = session.PutAsync(review.Id, new { rating = 1, title = "変更", body = "変更", expectedUpdatedAt = (DateTimeOffset?)null }, token);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            // pg_stat_activityの統計スナップショットは同一トランザクション内で保持されるため更新する。
            await db.Database.ExecuteSqlRawAsync("SELECT pg_stat_clear_snapshot()", timeout.Token);
            var waiting = await db.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM pg_stat_activity WHERE pg_backend_pid() = ANY(pg_blocking_pids(pid))").SingleAsync(timeout.Token);
            if (waiting >= 2) break;
            await Task.Delay(25, timeout.Token);
        }
        if (delete)
            await db.Topics.Where(value => value.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(value => value.DeletedAt, DateTimeOffset.UtcNow));
        else
            await db.Topics.Where(value => value.Id == session.TopicId).ExecuteUpdateAsync(set => set.SetProperty(value => value.IsPublished, false));
        await transaction.CommitAsync();
        using var post = await posting;
        using var edit = await editing;
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        Assert.Equal(1, await session.CountAsync());
        Assert.Equal(review.Body, (await db.Reviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(value => value.Id == review.Id)).Body);
    }

    private sealed class Session(WebApplicationFactory<Program> app, HttpClient client, string authorId, int topicId) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> App { get; } = app;
        public HttpClient Client { get; } = client;
        public string AuthorId { get; } = authorId;
        public int TopicId { get; } = topicId;
        public List<string> VoterIds { get; } = [];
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
        public async Task<HttpResponseMessage> PutAsync(int id, object input, string? token = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/reviews/{id}") { Content = JsonContent.Create(input) };
            request.Headers.Add("X-CSRF-TOKEN", token ?? await GetTokenAsync());
            return await Client.SendAsync(request);
        }
        public async Task<HttpResponseMessage> DeleteAsync(int id, object input, string? token = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/reviews/{id}") { Content = JsonContent.Create(input) };
            request.Headers.Add("X-CSRF-TOKEN", token ?? await GetTokenAsync());
            return await Client.SendAsync(request);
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
            var topic = new Topic { Name = "投稿API-" + Guid.NewGuid().ToString("N"), ImageBlobName = "test.png", IsPublished = true };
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
            foreach (var voterId in VoterIds)
            {
                var voter = await users.FindByIdAsync(voterId);
                if (voter is not null) Assert.True((await users.DeleteAsync(voter)).Succeeded);
            }
            var user = await users.FindByIdAsync(AuthorId);
            if (user is not null) Assert.True((await users.DeleteAsync(user)).Succeeded);
            Client.Dispose();
            await App.DisposeAsync();
        }
    }
}
