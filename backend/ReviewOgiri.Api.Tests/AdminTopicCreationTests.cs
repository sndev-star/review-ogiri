using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

[Collection("Topic database")]
public class AdminTopicCreationTests
{
    private const string Endpoint = "/api/admin/topics";
    private static readonly byte[] PngImage = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9fz6cAAAAASUVORK5CYII=");

    [Fact(DisplayName = "お題登録APIは未ログインと一般ユーザーを拒否する")]
    public async Task CreateTopic_RejectsAnonymousAndNonAdmin()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();

        using var anonymous = await PostAsync(client, "権限テスト", role: null);
        using var member = await PostAsync(client, "権限テスト", role: "Member");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, member.StatusCode);
        Assert.Equal(0, images.UploadCount);
    }

    [Fact(DisplayName = "お題登録APIは偽装送信対策トークンのない投稿を拒否する")]
    public async Task CreateTopic_RejectsMissingCsrfToken()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();

        using var response = await PostAsync(client, "トークンなし", "Admin", includeCsrf: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, images.UploadCount);
    }

    [Fact(DisplayName = "お題登録APIは不正な入力を画像保存前に拒否する")]
    public async Task CreateTopic_RejectsInvalidInputBeforeUploading()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();

        // 入力不備でBlob保存へ進まないことを、画像保存回数でも確認する。
        using var blankName = await PostAsync(client, "   ", "Admin");
        using var longName = await PostAsync(client, new string('あ', 51), "Admin");
        using var tooManyTags = await PostAsync(client, "タグ過多", "Admin", tags: ["1", "2", "3", "4", "5", "6"]);
        using var longTag = await PostAsync(client, "長いタグ", "Admin", tags: [new string('あ', 51)]);
        using var duplicateTags = await PostAsync(client, "タグ重複", "Admin", tags: ["言葉", " 言葉 "]);
        using var missingImage = await PostAsync(client, "画像なし", "Admin", includeImage: false);
        using var wrongFormat = await PostAsync(client, "未対応形式", "Admin", fileName: "image.gif");
        using var wrongImage = await PostAsync(client, "偽画像", "Admin", imageBytes: [1, 2, 3]);
        using var oversizedImage = await PostAsync(client, "大きすぎる画像", "Admin",
            imageBytes: new byte[5_000_001]);

        foreach (var response in new[]
                 { blankName, longName, tooManyTags, longTag, duplicateTags, missingImage, wrongFormat, wrongImage, oversizedImage })
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, images.UploadCount);
    }

    [Fact(DisplayName = "お題登録APIはお題とタグを保存し同名のお題を拒否する")]
    public async Task CreateTopic_SavesTopicAndTags_ThenRejectsSameName()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var name = $"お題-{Guid.NewGuid():N}";
        var secondName = $"別のお題-{Guid.NewGuid():N}";
        var tagNames = new[] { $"言葉-{Guid.NewGuid():N}", $"会話-{Guid.NewGuid():N}" };

        try
        {
            using var created = await PostAsync(client, $" {name} ", "Admin", tags: tagNames);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var id = body.RootElement.GetProperty("id").GetInt32();
            Assert.True(id > 0);

            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var topic = await db.Topics.Include(value => value.TopicTags).ThenInclude(link => link.Tag)
                .SingleAsync(value => value.Id == id);
            Assert.Equal(name, topic.Name);
            Assert.Equal(tagNames.Order(), topic.TopicTags.Select(link => link.Tag.Name).Order());
            Assert.Equal(1, images.UploadCount);

            using var second = await PostAsync(client, secondName, "Admin", tags: [tagNames[0]]);
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            using var secondBody = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
            Assert.True(secondBody.RootElement.GetProperty("id").GetInt32() > id);
            Assert.Equal(1, await db.Tags.CountAsync(tag => tag.Name == tagNames[0]));

            using var duplicate = await PostAsync(client, name, "Admin");
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal(2, images.UploadCount);
        }
        finally
        {
            // テスト専用DB内で、このテストが作った行だけを消す。
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            await db.Topics.Where(topic => topic.Name == name || topic.Name == secondName).ExecuteDeleteAsync();
            await db.Tags.Where(tag => tagNames.Contains(tag.Name)).ExecuteDeleteAsync();
        }
    }

    [Fact(DisplayName = "お題編集は画像を保持しタグを変更、並行編集を拒否しIDと登録日を維持する")]
    public async Task EditTopic_PreservesIdentityAndImage_RejectsConcurrentEdits()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin", tags: [prefix + "旧"]);
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var before = await db.Topics.AsNoTracking().SingleAsync(value => value.Id == id);
            db.Users.Add(new ApplicationUser { Id = prefix, UserName = prefix, DisplayName = "編集テスト投稿者" });
            var review = new Review { TopicId = id, AuthorId = prefix, Rating = 4, Title = "既存レビュー", Body = "本文を保持する" };
            db.Reviews.Add(review);
            await db.SaveChangesAsync();
            using var updated = await PostAsync(client, prefix + "新", "Admin", tags: [prefix + "新タグ"],
                includeImage: false, id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
            var after = await db.Topics.AsNoTracking().Include(value => value.TopicTags).ThenInclude(link => link.Tag)
                .SingleAsync(value => value.Id == id);
            Assert.Equal(before.CreatedAt, after.CreatedAt);
            Assert.Equal(before.ImageBlobName, after.ImageBlobName);
            Assert.Equal(prefix + "新", after.Name);
            Assert.Equal([prefix + "新タグ"], after.TopicTags.Select(link => link.Tag.Name));
            Assert.Equal(1, images.UploadCount);
            Assert.Empty(images.Deleted);
            var storedReview = await db.Reviews.AsNoTracking().SingleAsync(value => value.Id == review.Id);
            Assert.Equal(id, storedReview.TopicId);
            Assert.Equal(review.Body, storedReview.Body);
            Assert.Equal(review.CreatedAt, storedReview.CreatedAt);

            var current = await ReadEditAsync(client, id);
            var responses = await Task.WhenAll(
                PostAsync(client, prefix + "A", "Admin", includeImage: false, id: id, version: current.Version),
                PostAsync(client, prefix + "B", "Admin", includeImage: false, id: id, version: current.Version));
            try
            {
                Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
                Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            }
            finally { foreach (var response in responses) response.Dispose(); }
            using var stale = await PostAsync(client, prefix, "Admin", id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(1, images.UploadCount);
        }
        finally { await CleanupEditAsync(app, id, prefix); }
    }

    [Fact(DisplayName = "お題編集は画像を差し替え公開表示を更新し旧画像を後片付けする")]
    public async Task EditTopic_ReplacesImageAndUpdatesPublicDetail()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin", tags: [prefix]);
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            using var updated = await PostAsync(client, prefix + "変更", "Admin", id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
            Assert.Equal(2, images.UploadCount);
            Assert.Single(images.Deleted);
            var detail = await client.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{id}");
            Assert.Equal(prefix + "変更", detail!.Name);
            Assert.Empty(detail.Tags);
            Assert.NotEqual(initial.Version, (await ReadEditAsync(client, id)).Version);
        }
        finally { await CleanupEditAsync(app, id, prefix); }
    }

    [Fact(DisplayName = "お題編集は権限CSRF入力重複と削除済みを検証し失敗時に内容を保持する")]
    public async Task EditTopic_RejectsInvalidRequestsWithoutChanges()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0, otherId = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin");
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            using var other = await PostAsync(client, prefix + "別", "Admin");
            otherId = (await other.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            using var anonymous = await PostAsync(client, prefix, null, id: id, version: initial.Version);
            using var member = await PostAsync(client, prefix, "Member", id: id, version: initial.Version);
            using var csrf = await PostAsync(client, prefix, "Admin", includeCsrf: false, id: id, version: initial.Version);
            using var invalid = await PostAsync(client, " ", "Admin", id: id, version: initial.Version);
            using var badImage = await PostAsync(client, prefix, "Admin", imageBytes: [1], id: id, version: initial.Version);
            using var duplicate = await PostAsync(client, prefix + "別", "Admin", id: id, version: initial.Version);
            using var missing = await PostAsync(client, prefix, "Admin", id: int.MaxValue, version: initial.Version);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, member.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, badImage.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var getAnonymous = await client.GetAsync($"{Endpoint}/{id}");
            Assert.Equal(HttpStatusCode.Unauthorized, getAnonymous.StatusCode);
            Assert.Equal(initial.Version, (await ReadEditAsync(client, id)).Version);
            Assert.Equal(2, images.UploadCount);
            Assert.Empty(images.Deleted);
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            await db.Topics.Where(value => value.Id == id).ExecuteUpdateAsync(set => set.SetProperty(value => value.DeletedAt, DateTimeOffset.UtcNow));
            using var deleted = await PostAsync(client, prefix, "Admin", id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
            using var get = new HttpRequestMessage(HttpMethod.Get, $"{Endpoint}/{id}");
            get.Headers.Add("X-Test-Role", "Admin");
            using var getDeleted = await client.SendAsync(get);
            Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);
        }
        finally
        {
            await CleanupEditAsync(app, id, prefix);
            await CleanupEditAsync(app, otherId, prefix);
        }
    }

    [Fact(DisplayName = "画像差し替えのDB保存失敗時は新画像だけを片付け現在の画像と内容を保持する")]
    public async Task EditTopic_DatabaseFailureKeepsOldImage()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin");
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var originalBlob = (await db.Topics.AsNoTracking().SingleAsync(value => value.Id == id)).ImageBlobName;
            // 事前検証の後に別のお題が同名で登録される状況を再現し、DBの一意制約を通す。
            images.AfterUpload = async () =>
            {
                using var insertScope = app.Services.CreateScope();
                var insertDb = insertScope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
                insertDb.Topics.Add(new Topic { Name = prefix + "競合", ImageBlobName = "test-race.png" });
                await insertDb.SaveChangesAsync();
            };
            using var updated = await PostAsync(client, prefix + "競合", "Admin", id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.Conflict, updated.StatusCode);
            Assert.Single(images.Deleted);
            Assert.DoesNotContain(originalBlob, images.Deleted);
            Assert.Equal(initial.Version, (await ReadEditAsync(client, id)).Version);
        }
        finally { await CleanupEditAsync(app, id, prefix); }
    }

    [Fact(DisplayName = "非公開登録は公開APIに出ず管理者だけが取得でき再公開時に同じデータを表示する")]
    public async Task Publication_DefaultPrivate_AdminAccessAndRepublish()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin", tags: [prefix], isPublished: null);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            Assert.False(initial.IsPublished);
            Assert.Equal([prefix], initial.Tags);
            Assert.Equal($"/api/admin/topics/{id}/image", initial.ImageUrl);
            foreach (var url in new[] { $"/api/topics/{id}", $"/api/topics/{id}/image", $"/api/topics/{id}/reviews" })
            {
                using var hidden = await client.GetAsync(url);
                Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            }
            var published = await client.GetFromJsonAsync<TopicPageResponse>("/api/topics");
            Assert.DoesNotContain(published!.Items, value => value.Id == id);
            foreach (var role in new string?[] { null, "Member", "Admin" })
            {
                foreach (var path in new[] { Endpoint, initial.ImageUrl })
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, path);
                    if (role is not null) request.Headers.Add("X-Test-Role", role);
                    using var response = await client.SendAsync(request);
                    Assert.Equal(role is null ? HttpStatusCode.Unauthorized : role == "Member" ? HttpStatusCode.Forbidden : HttpStatusCode.OK, response.StatusCode);
                    if (role == "Admin" && path == Endpoint)
                    {
                        var page = (await response.Content.ReadFromJsonAsync<AdminTopicPageResponse>())!;
                        Assert.False(Assert.Single(page.Items, value => value.Id == id).IsPublished);
                    }
                }
            }
            using var duplicate = await PostAsync(client, prefix, "Admin");
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            using var publish = await PostAsync(client, prefix, "Admin", tags: [prefix], includeImage: false, id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.NoContent, publish.StatusCode);
            var detail = await client.GetFromJsonAsync<TopicDetailResponse>($"/api/topics/{id}");
            Assert.Equal(prefix, detail!.Name);
            Assert.Equal([prefix], detail.Tags);
            Assert.Equal(1, images.UploadCount);
            Assert.Empty(images.Deleted);
            // 公開状態だけの変更でも以前のフォームを競合として拒否する。
            using var stale = await PostAsync(client, prefix, "Admin", includeImage: false, id: id, version: initial.Version, isPublished: false);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }
        finally { await CleanupEditAsync(app, id, prefix); }
    }

    [Theory(DisplayName = "公開・非公開のお題を論理削除し関連データを保持、管理公開APIから除外する")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteTopic_PreservesDataAndHidesTopic(bool published)
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin", tags: [prefix], isPublished: published);
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
            var before = await db.Topics.IgnoreQueryFilters().AsNoTracking().SingleAsync(value => value.Id == id);
            db.Users.Add(new ApplicationUser { Id = prefix, UserName = prefix, DisplayName = "削除テスト投稿者" });
            var review = new Review { TopicId = id, AuthorId = prefix, Rating = 4, Title = "既存レビュー", Body = "本文を保持する" };
            db.Reviews.Add(review);
            await db.SaveChangesAsync();
            using var deleted = await DeleteAsync(client, id, initial.Version);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            var after = await db.Topics.IgnoreQueryFilters().AsNoTracking().SingleAsync(value => value.Id == id);
            Assert.NotNull(after.DeletedAt);
            Assert.Equal(before.Name, after.Name);
            Assert.Equal(before.CreatedAt, after.CreatedAt);
            Assert.Equal(before.ImageBlobName, after.ImageBlobName);
            Assert.Equal(before.IsPublished, after.IsPublished);
            Assert.Equal(1, await db.TopicTags.IgnoreQueryFilters().CountAsync(value => value.TopicId == id));
            var stored = await db.Reviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(value => value.Id == review.Id);
            Assert.Equal(review.Body, stored.Body);
            Assert.Equal(review.CreatedAt, stored.CreatedAt);
            Assert.Null(stored.UpdatedAt);
            Assert.Empty(images.Deleted);
            foreach (var path in new[] { $"{Endpoint}/{id}", $"{Endpoint}/{id}/image", $"/api/topics/{id}", $"/api/topics/{id}/image", $"/api/topics/{id}/reviews", $"/api/reviews/{review.Id}" })
            {
                using var get = new HttpRequestMessage(HttpMethod.Get, path);
                get.Headers.Add("X-Test-Role", "Admin");
                using var hidden = await client.SendAsync(get);
                Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            }
            using var list = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            list.Headers.Add("X-Test-Role", "Admin");
            using var listResponse = await client.SendAsync(list);
            var page = (await listResponse.Content.ReadFromJsonAsync<AdminTopicPageResponse>())!;
            Assert.DoesNotContain(page.Items, value => value.Id == id);
            Assert.DoesNotContain((await client.GetFromJsonAsync<TopicPageResponse>("/api/topics"))!.Items, value => value.Id == id);
            using var repeated = await DeleteAsync(client, id, initial.Version);
            Assert.Equal(HttpStatusCode.NotFound, repeated.StatusCode);
            using var editDeleted = await PostAsync(client, prefix, "Admin", includeImage: false, id: id, version: initial.Version);
            Assert.Equal(HttpStatusCode.NotFound, editDeleted.StatusCode);
            // 論理削除済みの名前は再利用できるが、IDや関連レビューは新しいお題へ引き継がない。
            using var reused = await PostAsync(client, prefix, "Admin");
            Assert.Equal(HttpStatusCode.Created, reused.StatusCode);
            Assert.NotEqual(id, (await reused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32());
        }
        finally { await CleanupEditAsync(app, id, prefix); }
    }

    [Fact(DisplayName = "お題削除は権限CSRF版の不備と編集競合を拒否し変更しない")]
    public async Task DeleteTopic_RejectsInvalidAndStaleRequests()
    {
        var images = new FakeTopicImageStore();
        await using var app = CreateApp(images);
        using var client = app.CreateClient();
        var prefix = Guid.NewGuid().ToString("N");
        int id = 0;
        try
        {
            using var created = await PostAsync(client, prefix, "Admin");
            id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var initial = await ReadEditAsync(client, id);
            using var anonymous = await DeleteAsync(client, id, initial.Version, role: null);
            using var member = await DeleteAsync(client, id, initial.Version, role: "Member");
            using var csrf = await DeleteAsync(client, id, initial.Version, includeCsrf: false);
            using var blank = await DeleteAsync(client, id, "");
            using var missing = await DeleteAsync(client, int.MaxValue, initial.Version);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, member.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal(initial.Version, (await ReadEditAsync(client, id)).Version);
            using var edit = await PostAsync(client, prefix, "Admin", includeImage: false, id: id, version: initial.Version, isPublished: false);
            Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
            using var stale = await DeleteAsync(client, id, initial.Version);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var current = await ReadEditAsync(client, id);
            Assert.False(current.IsPublished);
            var simultaneous = await Task.WhenAll(DeleteAsync(client, id, current.Version), DeleteAsync(client, id, current.Version));
            try
            {
                Assert.Single(simultaneous, value => value.StatusCode == HttpStatusCode.NoContent);
                Assert.Single(simultaneous, value => value.StatusCode == HttpStatusCode.NotFound);
            }
            finally { foreach (var item in simultaneous) item.Dispose(); }
            Assert.Empty(images.Deleted);
        }
        finally { await CleanupEditAsync(app, id, prefix); }
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, int id, string version, string? role = "Admin", bool includeCsrf = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Endpoint}/{id}") { Content = JsonContent.Create(new { expectedVersion = version }) };
        if (role is not null) request.Headers.Add("X-Test-Role", role);
        if (includeCsrf)
        {
            using var csrf = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
            if (role is not null) csrf.Headers.Add("X-Test-Role", role);
            using var tokenResponse = await client.SendAsync(csrf);
            var token = await tokenResponse.Content.ReadFromJsonAsync<JsonElement>();
            request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        }
        return await client.SendAsync(request);
    }

    private static async Task<TopicEditResponse> ReadEditAsync(HttpClient client, int id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Endpoint}/{id}");
        request.Headers.Add("X-Test-Role", "Admin");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TopicEditResponse>())!;
    }

    private static async Task CleanupEditAsync(WebApplicationFactory<Program> app, int id, string prefix)
    {
        // CreateAppでテスト専用DBを確認済み。作ったお題と固有名のタグだけを片付ける。
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewOgiriDbContext>();
        await db.Reviews.IgnoreQueryFilters().Where(value => value.AuthorId == prefix).ExecuteDeleteAsync();
        await db.Topics.IgnoreQueryFilters().Where(value => value.Id == id || value.Name.StartsWith(prefix)).ExecuteDeleteAsync();
        await db.Tags.Where(value => value.Name.StartsWith(prefix)).ExecuteDeleteAsync();
        await db.Users.Where(value => value.Id == prefix).ExecuteDeleteAsync();
    }

    private static WebApplicationFactory<Program> CreateApp(FakeTopicImageStore images) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var connectionString = configuration.Build().GetConnectionString("TestConnection")
                    ?? throw new InvalidOperationException("TestConnection is required for API integration tests.");
                var connection = new NpgsqlConnectionStringBuilder(connectionString);
                // このテストはDBへ書き込むため、開発DBなどへの誤接続をここで拒否する。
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
                // 実ユーザーのDPAPI鍵をテストホストから読み込まない。
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                // HTTP経由の認可・保存を検証しつつ、実Blobへの書き込みは行わない。
                services.RemoveAll<ITopicImageStore>();
                services.AddSingleton<ITopicImageStore>(images);
                services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    options.DefaultAuthenticateScheme = "Test";
                    options.DefaultChallengeScheme = "Test";
                    options.DefaultForbidScheme = "Test";
                });
            });
        });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string name, string? role,
        string[]? tags = null, bool includeImage = true, byte[]? imageBytes = null,
        string fileName = "image.png", bool includeCsrf = true, int? id = null, string? version = null, bool? isPublished = true)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(name), "Name");
        if (isPublished.HasValue) form.Add(new StringContent(isPublished.Value.ToString()), "IsPublished");
        if (version is not null) form.Add(new StringContent(version), "ExpectedVersion");
        foreach (var tag in tags ?? [])
            form.Add(new StringContent(tag), "Tags");
        if (includeImage)
        {
            var image = new ByteArrayContent(imageBytes ?? PngImage);
            image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(image, "Image", fileName);
        }

        using var request = new HttpRequestMessage(id is null ? HttpMethod.Post : HttpMethod.Put,
            id is null ? Endpoint : $"{Endpoint}/{id}") { Content = form };
        if (role is not null)
            request.Headers.Add("X-Test-Role", role);
        if (includeCsrf)
        {
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
            if (role is not null)
                tokenRequest.Headers.Add("X-Test-Role", role);
            using var tokenResponse = await client.SendAsync(tokenRequest);
            tokenResponse.EnsureSuccessStatusCode();
            using var tokenBody = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
            request.Headers.Add("X-CSRF-TOKEN", tokenBody.RootElement.GetProperty("token").GetString());
        }
        return await client.SendAsync(request);
    }

    private sealed class FakeTopicImageStore : ITopicImageStore
    {
        public int UploadCount { get; private set; }
        public List<string> Deleted { get; } = [];
        public Func<Task>? AfterUpload { get; set; }

        public async Task<string> UploadAsync(Stream image, string contentType, string extension,
            CancellationToken cancellationToken)
        {
            UploadCount++;
            if (AfterUpload is not null) await AfterUpload();
            return $"test-{Guid.NewGuid():N}{extension}";
        }

        public Task DeleteAsync(string blobName, CancellationToken cancellationToken)
        {
            Deleted.Add(blobName);
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(new MemoryStream(PngImage));
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "test-user") };
            if (role == AuthorizationPolicies.AdminRole)
                claims.Add(new Claim(ClaimTypes.Role, AuthorizationPolicies.AdminRole));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
