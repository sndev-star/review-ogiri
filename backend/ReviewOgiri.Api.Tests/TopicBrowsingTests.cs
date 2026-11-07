using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

// 一覧の件数・ページングに別クラスの登録が混ざらないよう、同じDBのお題テストを直列化する。
[Collection("Topic database")]
public class TopicBrowsingTests
{
    [Fact(DisplayName = "お題一覧は公開中のお題を新着順で24件ずつ返す")]
    public async Task GetPage_ReturnsPublishedTopicsInPages()
    {
        await using var app = CreateApp();
        var topics = Enumerable.Range(0, 25).Select(index => NewTopic(index)).ToArray();
        var deleted = NewTopic(99);
        deleted.DeletedAt = DateTimeOffset.UtcNow;
        var tag = new Tag { Id = Guid.NewGuid(), Name = "一覧タグ-" + Guid.NewGuid().ToString("N") };
        topics[24].TopicTags.Add(new TopicTag { Topic = topics[24], Tag = tag });

        await SeedAsync(app, [.. topics, deleted]);
        try
        {
            using var client = app.CreateClient();
            var first = await client.GetFromJsonAsync<TopicPageResponse>("/api/topics");
            var second = await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?page=2");

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(25, first.TotalCount);
            Assert.Equal(24, first.Items.Count);
            Assert.Equal(topics[24].Id, first.Items[0].Id);
            Assert.Equal(new[] { tag.Name }, first.Items[0].Tags);
            Assert.Single(second.Items);
            Assert.Equal(topics[0].Id, second.Items[0].Id);
            Assert.Empty(second.Items[0].Tags);
            Assert.DoesNotContain(first.Items, item => item.Id == deleted.Id);
            Assert.All(first.Items, item =>
            {
                Assert.Null(item.AverageRating);
                Assert.Equal(0, item.ReviewCount);
            });
        }
        finally
        {
            await DeleteAsync(app, [.. topics, deleted]);
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            await db.Tags.Where(value => value.Id == tag.Id).ExecuteDeleteAsync();
        }
    }

    [Fact(DisplayName = "お題詳細と画像は公開中のお題だけ返す")]
    public async Task GetDetailAndImage_ExcludeDeletedTopic()
    {
        await using var app = CreateApp();
        var active = NewTopic(1);
        var deleted = NewTopic(2);
        deleted.DeletedAt = DateTimeOffset.UtcNow;
        var tag = new Tag { Id = Guid.NewGuid(), Name = "タグ-" + Guid.NewGuid().ToString("N") };
        active.TopicTags.Add(new TopicTag { Topic = active, Tag = tag });

        await SeedAsync(app, [active, deleted]);
        try
        {
            using var client = app.CreateClient();
            var detail = await client.GetFromJsonAsync<TopicDetailResponse>("/api/topics/" + active.Id);
            Assert.NotNull(detail);
            Assert.Equal(active.Name, detail.Name);
            Assert.Equal(new[] { tag.Name }, detail.Tags);
            Assert.Equal("/api/topics/" + active.Id + "/image", detail.ImageUrl);

            using var image = await client.GetAsync(detail.ImageUrl);
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4e, 0x47 }, await image.Content.ReadAsByteArrayAsync());

            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/topics/" + deleted.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/topics/" + deleted.Id + "/image")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/topics?page=0")).StatusCode);
        }
        finally
        {
            await DeleteAsync(app, [active, deleted]);
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            await db.Tags.Where(value => value.Id == tag.Id).ExecuteDeleteAsync();
        }
    }

    [Fact(DisplayName = "お題一覧はレビュー数でページ分け前に並び替え、集計に退会者の投稿と編集・削除を反映する")]
    public async Task GetPage_ReturnsReviewAggregatesAndReflectsChanges()
    {
        await using var app = CreateApp();
        Topic[] topics = [NewTopic(1), NewTopic(2), NewTopic(3), NewTopic(4),
            .. Enumerable.Range(5, 23).Select(NewTopic)];
        topics[2].IsPublished = false;
        topics[3].DeletedAt = DateTimeOffset.UtcNow;
        await SeedAsync(app, topics);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        var authors = new[] {
            new ApplicationUser { Id = Guid.NewGuid().ToString(), DisplayName = "投稿者" },
            new ApplicationUser { Id = Guid.NewGuid().ToString(), DisplayName = "退会者", DeletedAt = DateTimeOffset.UtcNow }
        };
        try
        {
            db.Users.AddRange(authors);
            var first = new Review { TopicId = topics[0].Id, AuthorId = authors[0].Id, Rating = 2, Title = "評価2", Body = "本文" };
            db.Reviews.AddRange(first,
                new Review { TopicId = topics[0].Id, AuthorId = authors[1].Id, Rating = 5, Title = "評価5", Body = "本文" },
                new Review { TopicId = topics[2].Id, AuthorId = authors[0].Id, Rating = 1, Title = "非公開", Body = "本文" },
                new Review { TopicId = topics[3].Id, AuthorId = authors[0].Id, Rating = 1, Title = "削除済み", Body = "本文" });
            await db.SaveChangesAsync();
            using var client = app.CreateClient();
            var most = (await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?sort=reviews-desc"))!;
            var fewest = (await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?sort=reviews-asc"))!;
            var fewestSecond = (await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?sort=reviews-asc&page=2"))!;
            Assert.Equal(25, most.TotalCount);
            Assert.Equal(topics[0].Id, most.Items[0].Id);
            Assert.Equal(topics[^1].Id, most.Items[1].Id);
            Assert.Equal(topics[^1].Id, fewest.Items[0].Id);
            Assert.All(fewest.Items, item => Assert.Equal(0, item.ReviewCount));
            Assert.Equal(topics[0].Id, Assert.Single(fewestSecond.Items).Id);
            using var invalidSort = await client.GetAsync("/api/topics?sort=invalid");
            Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);

            var page = most;
            Assert.DoesNotContain(page.Items, item => item.Id == topics[2].Id || item.Id == topics[3].Id);
            var item = Assert.Single(page.Items, item => item.Id == topics[0].Id);
            Assert.Equal(3.5, item.AverageRating);
            Assert.Equal(2, item.ReviewCount);
            var detail = (await client.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{topics[0].Id}"))!;
            Assert.Equal(detail.AverageRating, item.AverageRating);
            Assert.Equal(detail.ReviewCount, item.ReviewCount);
            var empty = Assert.Single(fewest.Items, item => item.Id == topics[1].Id);
            Assert.Null(empty.AverageRating);
            Assert.Equal(0, empty.ReviewCount);
            await db.Reviews.Where(review => review.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(review => review.Rating, 3));
            page = (await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?sort=reviews-desc"))!;
            Assert.Equal(4, Assert.Single(page.Items, item => item.Id == topics[0].Id).AverageRating);
            await db.Reviews.Where(review => review.Id == first.Id).ExecuteDeleteAsync();
            page = (await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?sort=reviews-desc"))!;
            item = Assert.Single(page.Items, item => item.Id == topics[0].Id);
            Assert.Equal(5, item.AverageRating);
            Assert.Equal(1, item.ReviewCount);
            await db.Reviews.Where(review => review.TopicId == topics[0].Id).ExecuteDeleteAsync();
            page = (await client.GetFromJsonAsync<TopicPageResponse>("/api/topics?page=2&sort=reviews-desc"))!;
            item = Assert.Single(page.Items, item => item.Id == topics[0].Id);
            Assert.Null(item.AverageRating);
            Assert.Equal(0, item.ReviewCount);
        }
        finally
        {
            var ids = topics.Select(topic => topic.Id).ToArray();
            await db.Reviews.IgnoreQueryFilters().Where(review => ids.Contains(review.TopicId)).ExecuteDeleteAsync();
            await DeleteAsync(app, topics);
            var authorIds = authors.Select(author => author.Id).ToArray();
            await db.Users.Where(user => authorIds.Contains(user.Id)).ExecuteDeleteAsync();
        }
    }

    private static Topic NewTopic(int index) => new()
    {
        IsPublished = true,
        Name = "閲覧テスト-" + index + "-" + Guid.NewGuid().ToString("N"),
        ImageBlobName = Guid.NewGuid().ToString("N") + ".png",
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(index)
    };

    private static async Task SeedAsync(WebApplicationFactory<Program> app, Topic[] topics)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        db.Topics.AddRange(topics);
        await db.SaveChangesAsync();
    }

    private static async Task DeleteAsync(WebApplicationFactory<Program> app, Topic[] topics)
    {
        var ids = topics.Select(topic => topic.Id).ToArray();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        // 論理削除済みのお題も、このテストで追加した行だけを片付ける。
        await db.Topics.IgnoreQueryFilters().Where(topic => ids.Contains(topic.Id)).ExecuteDeleteAsync();
    }

    private static WebApplicationFactory<Program> CreateApp() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var connectionString = configuration.Build().GetConnectionString("TestConnection")
                    ?? throw new InvalidOperationException("TestConnection is required.");
                var connection = new NpgsqlConnectionStringBuilder(connectionString);
                // DBへ書き込む前に、このプロジェクトのテスト専用DBであることを検証する。
                if (connection.Host != "127.0.0.1" || connection.Port != 5434 ||
                    connection.Database != "review_ogiri_test")
                    throw new InvalidOperationException("Refusing to modify a non-test database.");
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITopicImageStore>();
                services.AddSingleton<ITopicImageStore>(new FakeTopicImageStore());
            });
        });

    private sealed class FakeTopicImageStore : ITopicImageStore
    {
        public Task<string> UploadAsync(Stream image, string contentType, string extension,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(string blobName, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(new MemoryStream([0x89, 0x50, 0x4e, 0x47]));
    }
}
