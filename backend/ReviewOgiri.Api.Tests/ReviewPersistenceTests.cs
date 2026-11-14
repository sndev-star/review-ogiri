using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

// 一時スキーマのMigrationとHTTP経由のDB操作が重なると接続のI/O中断が再現するため、同じグループで直列実行する。
[Collection("Topic database")]
public class ReviewPersistenceTests
{
    [Fact(DisplayName = "ゲスト投稿Migrationは既存投稿を保持し、同じお題の複数ゲストを保存できる")]
    public async Task GuestMigration_PreservesExistingReviewAndAllowsMultipleGuests()
    {
        await using var store = await TestStore.CreateAsync(seedReview: true);
        var db = store.Db;
        var existing = await db.Reviews.SingleAsync();
        Assert.Equal("existing-author", existing.AuthorId);
        Assert.Equal("移行前のレビュー", existing.Title);
        var first = store.NewReview();
        first.AuthorId = null;
        var second = store.NewReview();
        second.AuthorId = null;
        db.Reviews.AddRange(first, second);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(3, await db.Reviews.CountAsync());
        var guests = await db.Reviews.Include(review => review.Author).Where(review => review.AuthorId == null).ToArrayAsync();
        Assert.Equal(2, guests.Length);
        Assert.All(guests, review => Assert.Null(review.Author));
        Assert.Equal("existing-author", (await db.Reviews.SingleAsync(review => review.Id == existing.Id)).AuthorId);
    }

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
        Assert.Equal("既存の投稿者", review.Author!.DisplayName);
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

    [Fact(DisplayName = "票Migrationは既存レビューを保持し、投票の保存・取消・再投票とレビュー編集時の票保持ができる")]
    public async Task HelpfulVote_PreservesExistingReviewAndAllowsRevoting()
    {
        await using var store = await TestStore.CreateAsync(seedReview: true);
        var db = store.Db;
        Assert.False(db.Database.HasPendingModelChanges());
        var review = await db.Reviews.SingleAsync();
        Assert.Equal("移行前の本文", review.Body);
        db.Users.Add(new ApplicationUser { Id = "voter", DisplayName = "投票者" });
        await db.SaveChangesAsync();
        var vote = new ReviewHelpfulVote { ReviewId = review.Id, VoterId = "voter" };
        db.ReviewHelpfulVotes.Add(vote);
        await db.SaveChangesAsync();
        Assert.True(vote.Id > 0);
        Assert.NotEqual(default, vote.CreatedAt);
        var voteId = vote.Id;
        var createdAt = vote.CreatedAt;
        review.Body = "編集後の本文";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        vote = await db.ReviewHelpfulVotes.Include(value => value.Review).Include(value => value.Voter).SingleAsync();
        Assert.Equal(voteId, vote.Id);
        Assert.Equal(createdAt, vote.CreatedAt);
        Assert.Equal("編集後の本文", vote.Review.Body);
        Assert.Equal("投票者", vote.Voter.DisplayName);
        await db.ReviewHelpfulVotes.Where(value => value.Id == voteId).ExecuteDeleteAsync();
        db.ChangeTracker.Clear();
        Assert.Empty(await db.ReviewHelpfulVotes.ToListAsync());
        var revote = new ReviewHelpfulVote { ReviewId = review.Id, VoterId = "voter" };
        db.ReviewHelpfulVotes.Add(revote);
        await db.SaveChangesAsync();
        Assert.True(revote.Id > voteId);
    }

    [Fact(DisplayName = "DBは同じレビューへの重複投票と存在しないレビュー・投票者の参照を拒否する")]
    public async Task HelpfulVote_RejectsDuplicatesAndInvalidReferences()
    {
        await using var store = await TestStore.CreateAsync(seedReview: true);
        var db = store.Db;
        var reviewId = await db.Reviews.Select(value => value.Id).SingleAsync();
        db.Users.AddRange(new ApplicationUser { Id = "voter", DisplayName = "投票者" },
            new ApplicationUser { Id = "other-voter", DisplayName = "別の投票者" });
        await db.SaveChangesAsync();
        foreach (var invalid in new[] {
            new ReviewHelpfulVote { ReviewId = int.MaxValue, VoterId = "voter" },
            new ReviewHelpfulVote { ReviewId = reviewId, VoterId = "missing-user" },
            new ReviewHelpfulVote { ReviewId = reviewId, VoterId = null! }
        })
        {
            db.ReviewHelpfulVotes.Add(invalid);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(((PostgresException)error.InnerException!).SqlState,
                new[] { PostgresErrorCodes.ForeignKeyViolation, PostgresErrorCodes.NotNullViolation });
            db.ChangeTracker.Clear();
        }
        db.ReviewHelpfulVotes.Add(new ReviewHelpfulVote { ReviewId = reviewId, VoterId = "voter" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        db.ReviewHelpfulVotes.Add(new ReviewHelpfulVote { ReviewId = reviewId, VoterId = "voter" });
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicate.InnerException!).SqlState);
        db.ChangeTracker.Clear();
        var otherReview = store.NewReview();
        otherReview.AuthorId = "other-voter";
        db.Reviews.Add(otherReview);
        await db.SaveChangesAsync();
        db.ReviewHelpfulVotes.AddRange(
            new ReviewHelpfulVote { ReviewId = reviewId, VoterId = "other-voter" },
            new ReviewHelpfulVote { ReviewId = otherReview.Id, VoterId = "voter" });
        await db.SaveChangesAsync();
        Assert.Equal(3, await db.ReviewHelpfulVotes.CountAsync());
    }

    [Fact(DisplayName = "レビューの物理削除はDBで票も削除し、票を持つ投票者の物理削除は拒否する")]
    public async Task HelpfulVote_CascadesReviewDeletionAndRestrictsVoterDeletion()
    {
        await using var store = await TestStore.CreateAsync(seedReview: true);
        var db = store.Db;
        var reviewId = await db.Reviews.Select(value => value.Id).SingleAsync();
        db.Users.Add(new ApplicationUser { Id = "voter", DisplayName = "投票者" });
        db.ReviewHelpfulVotes.Add(new ReviewHelpfulVote { ReviewId = reviewId, VoterId = "voter" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Users.Where(value => value.Id == "voter").ExecuteDeleteAsync());
        Assert.Equal(PostgresErrorCodes.RestrictViolation, error.SqlState);
        // APIと同じ直接DELETEでも、EFの追跡に依存せず外部キーで票を片付ける。
        await db.Reviews.Where(value => value.Id == reviewId).ExecuteDeleteAsync();
        Assert.Empty(await db.ReviewHelpfulVotes.IgnoreQueryFilters().ToListAsync());
        Assert.True(await db.Users.AnyAsync(value => value.Id == "voter"));
        Assert.True(await db.Topics.AnyAsync(value => value.Id == store.TopicId));
    }

    [Fact(DisplayName = "お題の非公開・論理削除は票を保持して取得・集計から除外し、投稿者の退会は受けた票を保持する")]
    public async Task HelpfulVote_RespectsPublicationAndLogicalDeletion()
    {
        await using var store = await TestStore.CreateAsync(seedReview: true);
        var db = store.Db;
        var reviewId = await db.Reviews.Select(value => value.Id).SingleAsync();
        db.Users.Add(new ApplicationUser { Id = "voter", DisplayName = "投票者" });
        db.ReviewHelpfulVotes.Add(new ReviewHelpfulVote { ReviewId = reviewId, VoterId = "voter" });
        await db.SaveChangesAsync();
        var author = await db.Users.SingleAsync(value => value.Id == "existing-author");
        author.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.ReviewHelpfulVotes.CountAsync());
        var topic = await db.Topics.SingleAsync();
        topic.IsPublished = false;
        await db.SaveChangesAsync();
        Assert.Equal(0, await db.ReviewHelpfulVotes.CountAsync());
        Assert.Equal(0, await db.ReviewHelpfulVotes.Include(value => value.Review).CountAsync());
        Assert.Equal(1, await db.ReviewHelpfulVotes.IgnoreQueryFilters().CountAsync());
        topic.IsPublished = true;
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.ReviewHelpfulVotes.CountAsync());
        topic.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(0, await db.ReviewHelpfulVotes.CountAsync());
        Assert.Equal(1, await db.ReviewHelpfulVotes.IgnoreQueryFilters().CountAsync());
    }

    /// <summary>テストDB内の一時スキーマに限定してMigrationを実行し、終了時に同じスキーマだけを削除する。</summary>
    private sealed class TestStore(NpgsqlConnection admin, NpgsqlConnection connection, string schema,
        ReviewOgiriDbContext db, int topicId) : IAsyncDisposable
    {
        public ReviewOgiriDbContext Db { get; } = db;
        public int TopicId { get; } = topicId;
        public Review NewReview() => new() { TopicId = TopicId, AuthorId = "existing-author", Rating = 3, Title = "タイトル", Body = "本文" };

        public static async Task<TestStore> CreateAsync(bool seedReview = false)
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
                // 現在のEntityには後から追加されたRegisteredAtがあるため、当時の列だけで登録する。
                await using (var seedUser = new NpgsqlCommand("""
                    INSERT INTO "AspNetUsers" ("Id", "DisplayName", "EmailConfirmed", "PhoneNumberConfirmed",
                        "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                    VALUES ('existing-author', '既存の投稿者', false, false, false, false, 0)
                    """, connection))
                    await seedUser.ExecuteNonQueryAsync();
                // 旧スキーマには公開状態の列がないため、移行前データはSQLで登録する。
                await using var seedTopic = new NpgsqlCommand("INSERT INTO \"Topics\" (\"Name\", \"ImageBlobName\") VALUES ('既存のお題', 'existing.png') RETURNING \"Id\"", connection);
                var topicId = (int)(await seedTopic.ExecuteScalarAsync())!;
                await migrator.MigrateAsync("20261007113658_AddTopicPublication");
                if (seedReview)
                {
                    // 後から追加されたHiddenAtを参照せず、票テーブル追加前のデータ保持を検証する。
                    await using var seed = new NpgsqlCommand("""
                        INSERT INTO "Reviews" ("TopicId", "AuthorId", "Rating", "Title", "Body")
                        VALUES (@topicId, 'existing-author', 3, '移行前のレビュー', '移行前の本文')
                        """, connection);
                    seed.Parameters.AddWithValue("topicId", topicId);
                    await seed.ExecuteNonQueryAsync();
                }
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
