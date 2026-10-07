using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

public class ReviewPersistenceTests
{
    [Fact(DisplayName = "レビューMigrationは既存データを維持し、保存・更新・削除後の再投稿ができる")]
    public async Task Review_SavesUpdatesAndAllowsRepostingAfterDeletion()
    {
        await using var store = await TestStore.CreateAsync();
        var db = store.Db;
        Assert.False(db.Database.HasPendingModelChanges());
        var review = store.NewReview();
        review.Title = new string('あ', 50);
        review.Body = new string('い', 3000);
        review.Rating = 1;
        db.Reviews.Add(review);
        await db.SaveChangesAsync();
        Assert.True(review.Id > 0);
        Assert.NotEqual(default, review.CreatedAt);
        Assert.Null(review.UpdatedAt);
        var id = review.Id;
        var createdAt = review.CreatedAt;
        db.ChangeTracker.Clear();
        review = await db.Reviews.SingleAsync();
        review.Body = "編集した本文";
        review.Rating = 5;
        review.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        review = await db.Reviews.Include(value => value.Author).Include(value => value.Topic).SingleAsync();
        Assert.Equal(id, review.Id);
        Assert.Equal(createdAt, review.CreatedAt);
        Assert.NotNull(review.UpdatedAt);
        Assert.Equal("編集した本文", review.Body);
        Assert.Equal("既存の投稿者", review.Author.DisplayName);
        Assert.Equal("既存のお題", review.Topic.Name);
        // レビュー行を削除すれば一意制約の対象から外れ、同じお題へ再投稿できる。
        db.Reviews.Remove(review);
        await db.SaveChangesAsync();
        var repost = store.NewReview();
        db.Reviews.Add(repost);
        await db.SaveChangesAsync();
        Assert.True(repost.Id > id);
        Assert.Equal(1, await db.Reviews.CountAsync());
    }

    [Fact(DisplayName = "DBはレビューの重複・評価範囲・空欄・文字数超過・存在しない参照を拒否する")]
    public async Task Review_DatabaseRejectsInvalidRows()
    {
        await using var store = await TestStore.CreateAsync();
        var db = store.Db;
        var changes = new Action<Review>[] {
            review => review.Rating = 0, review => review.Rating = 6,
            review => review.Title = "", review => review.Title = " \t\r\n",
            review => review.Title = new string('あ', 51), review => review.Title = null!,
            review => review.Body = "", review => review.Body = " \t\r\n",
            review => review.Body = new string('あ', 3001), review => review.Body = null!,
            review => review.TopicId = int.MaxValue, review => review.AuthorId = "missing-user"
        };
        foreach (var change in changes)
        {
            var invalid = store.NewReview();
            change(invalid);
            db.Reviews.Add(invalid);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(((PostgresException)error.InnerException!).SqlState,
                new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.StringDataRightTruncation,
                    PostgresErrorCodes.NotNullViolation, PostgresErrorCodes.ForeignKeyViolation });
            db.ChangeTracker.Clear();
        }
        Assert.Equal(0, await db.Reviews.CountAsync());
        db.Reviews.Add(store.NewReview());
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        db.Reviews.Add(store.NewReview());
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicate.InnerException!).SqlState);
        db.ChangeTracker.Clear();
        // 別の投稿者なら同じお題に、同じ投稿者なら別のお題に投稿できる。
        db.Users.Add(new ApplicationUser { Id = "second-author", DisplayName = "別の投稿者" });
        var otherTopic = new Topic { Name = "別のお題", ImageBlobName = "other.png", IsPublished = true };
        db.Topics.Add(otherTopic);
        await db.SaveChangesAsync();
        var otherAuthorReview = store.NewReview();
        otherAuthorReview.AuthorId = "second-author";
        var otherTopicReview = store.NewReview();
        otherTopicReview.TopicId = otherTopic.Id;
        db.Reviews.AddRange(otherAuthorReview, otherTopicReview);
        await db.SaveChangesAsync();
        Assert.Equal(3, await db.Reviews.CountAsync());
    }

    [Fact(DisplayName = "お題の論理削除はレビューと集計を非公開にし、退会はレビューを保持し、親の物理削除を拒否する")]
    public async Task Review_RespectsDeletionAndWithdrawalBoundaries()
    {
        await using var store = await TestStore.CreateAsync();
        var db = store.Db;
        db.Reviews.Add(store.NewReview());
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<PostgresException>(() => db.Topics.Where(topic => topic.Id == store.TopicId).ExecuteDeleteAsync());
        await Assert.ThrowsAsync<PostgresException>(() => db.Users.Where(user => user.Id == "existing-author").ExecuteDeleteAsync());
        var author = await db.Users.SingleAsync();
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.Reviews.Include(review => review.Author).CountAsync());
        var topic = await db.Topics.SingleAsync();
        topic.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Null(await db.Reviews.SingleOrDefaultAsync());
        Assert.Empty(await db.Reviews.Include(review => review.Topic).ToListAsync());
        Assert.Equal(0, await db.Reviews.CountAsync());
        Assert.Null(await db.Reviews.Select(review => (double?)review.Rating).AverageAsync());
        Assert.Single(await db.Reviews.IgnoreQueryFilters().ToListAsync());
    }

    /// <summary>テストDB内の一時スキーマに限定してMigrationを実行し、終了時に同じスキーマだけを削除する。</summary>
    private sealed class TestStore(NpgsqlConnection admin, NpgsqlConnection connection, string schema,
        ReviewOgiriDbContext db, int topicId) : IAsyncDisposable
    {
        public ReviewOgiriDbContext Db { get; } = db;
        public int TopicId { get; } = topicId;
        public Review NewReview() => new() { TopicId = TopicId, AuthorId = "existing-author", Rating = 3, Title = "タイトル", Body = "本文" };

        public static async Task<TestStore> CreateAsync()
        {
            var configuration = new ConfigurationBuilder().AddUserSecrets("review-ogiri-2b79ef6b-32c5-49fa-95cb-a25c9e56190a").Build();
            var settings = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("TestConnection")
                ?? throw new InvalidOperationException("TestConnection is required."));
            if (settings.Host != "127.0.0.1" || settings.Port != 5434 || settings.Database != "review_ogiri_test")
                throw new InvalidOperationException("Refusing to modify a non-test database.");
            var schema = "review_test_" + Guid.NewGuid().ToString("N");
            var admin = new NpgsqlConnection(settings.ConnectionString);
            await admin.OpenAsync();
            await using (var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin))
                await create.ExecuteNonQueryAsync();
            settings.SearchPath = schema;
            settings.Pooling = false;
            var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync();
            var db = new ReviewOgiriDbContext(new DbContextOptionsBuilder<ReviewOgiriDbContext>()
                .UseNpgsql(connection, builder => builder.MigrationsHistoryTable("__EFMigrationsHistory", schema)).Options);
            var store = new TestStore(admin, connection, schema, db, 0);
            try
            {
                // 追加前のテーブルへ既存データを保存してからMigrationし、保持されることを確認する。
                var migrator = db.GetService<IMigrator>();
                await migrator.MigrateAsync("20261005070648_UseSequentialTopicIds");
                db.Users.Add(new ApplicationUser { Id = "existing-author", DisplayName = "既存の投稿者" });
                await db.SaveChangesAsync();
                // 旧スキーマには公開状態の列がないため、移行前データはSQLで登録する。
                await using var seedTopic = new NpgsqlCommand("INSERT INTO \"Topics\" (\"Name\", \"ImageBlobName\") VALUES ('既存のお題', 'existing.png') RETURNING \"Id\"", connection);
                var topicId = (int)(await seedTopic.ExecuteScalarAsync())!;
                await migrator.MigrateAsync();
                db.ChangeTracker.Clear();
                Assert.Equal("既存の投稿者", (await db.Users.SingleAsync()).DisplayName);
                Assert.Equal("existing.png", (await db.Topics.SingleAsync()).ImageBlobName);
                Assert.True((await db.Topics.SingleAsync()).IsPublished);
                return new TestStore(admin, connection, schema, db, topicId);
            }
            catch { await store.DisposeAsync(); throw; }
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await connection.DisposeAsync();
            // スキーマ名はこのテストで生成した値だけを使い、他のDBデータを削除しない。
            await using var drop = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
            await admin.DisposeAsync();
        }
    }
}
