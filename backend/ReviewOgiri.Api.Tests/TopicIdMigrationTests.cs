using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

public class TopicIdMigrationTests
{
    [Theory(DisplayName = "お題IDの移行は既存の内容・タグ・削除状態を保ち、その後は連番を採番する")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Migrate_PreservesExistingTopics_AndContinuesSequence(bool hasExistingTopics)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets("review-ogiri-2b79ef6b-32c5-49fa-95cb-a25c9e56190a")
            .Build();
        var connectionString = configuration.GetConnectionString("TestConnection")
            ?? throw new InvalidOperationException("TestConnection is required.");
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        // Migrationの検証は専用DB内の一時スキーマだけで行い、既存の開発データには触れない。
        if (settings.Host != "127.0.0.1" || settings.Port != 5434 || settings.Database != "review_ogiri_test")
            throw new InvalidOperationException("Refusing to modify a non-test database.");

        var schema = "topic_id_test_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(settings.ConnectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin))
            await create.ExecuteNonQueryAsync();
        try
        {
            settings.SearchPath = schema;
            settings.Pooling = false;
            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<ReviewOgiriDbContext>()
                .UseNpgsql(connection, builder => builder.MigrationsHistoryTable("__EFMigrationsHistory", schema))
                .Options;
            await using var db = new ReviewOgiriDbContext(options);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20260923150402_AddTopicsAndTags");
            if (hasExistingTopics)
            {
                // 行の挿入順が登録日時と異なっても、日時順で採番されることを検証する。
                await using var seed = new NpgsqlCommand("""
                    INSERT INTO "Topics" ("Id", "Name", "ImageBlobName", "CreatedAt", "DeletedAt") VALUES
                        ('22222222-2222-4222-8222-222222222222', '削除済みのお題', 'deleted.png', '2026-09-02T00:00:00Z', '2026-09-03T00:00:00Z'),
                        ('11111111-1111-4111-8111-111111111111', '既存のお題', 'active.png', '2026-09-01T00:00:00Z', NULL);
                    INSERT INTO "Tags" ("Id", "Name") VALUES ('33333333-3333-4333-8333-333333333333', '既存タグ');
                    INSERT INTO "TopicTags" ("TopicId", "TagId") VALUES
                        ('11111111-1111-4111-8111-111111111111', '33333333-3333-4333-8333-333333333333'),
                        ('22222222-2222-4222-8222-222222222222', '33333333-3333-4333-8333-333333333333');
                    """, connection);
                await seed.ExecuteNonQueryAsync();
            }

            await migrator.MigrateAsync();
            var topics = await db.Topics.IgnoreQueryFilters()
                .Include(topic => topic.TopicTags).ThenInclude(link => link.Tag)
                .OrderBy(topic => topic.Id).ToListAsync();
            Assert.Equal(hasExistingTopics ? 2 : 0, topics.Count);
            if (hasExistingTopics)
            {
                Assert.Equal(1, topics[0].Id);
                Assert.Equal("既存のお題", topics[0].Name);
                Assert.Equal("active.png", topics[0].ImageBlobName);
                Assert.Equal(DateTimeOffset.Parse("2026-09-01T00:00:00Z"), topics[0].CreatedAt);
                Assert.Null(topics[0].DeletedAt);
                Assert.True(topics[0].IsPublished);
                Assert.Equal(2, topics[1].Id);
                Assert.Equal("削除済みのお題", topics[1].Name);
                Assert.Equal("deleted.png", topics[1].ImageBlobName);
                Assert.Equal(DateTimeOffset.Parse("2026-09-02T00:00:00Z"), topics[1].CreatedAt);
                Assert.Equal(DateTimeOffset.Parse("2026-09-03T00:00:00Z"), topics[1].DeletedAt);
                Assert.False(topics[1].IsPublished);
                Assert.All(topics, topic =>
                {
                    var link = Assert.Single(topic.TopicTags);
                    Assert.Equal(topic.Id, link.TopicId);
                    Assert.Equal("既存タグ", link.Tag.Name);
                });
            }

            var next = new Topic { Name = "移行後のお題", ImageBlobName = "new.png", CreatedAt = DateTimeOffset.UtcNow };
            next.TopicTags.Add(new TopicTag { Topic = next, Tag = new Tag { Id = Guid.NewGuid(), Name = "新規タグ" } });
            db.Topics.Add(next);
            await db.SaveChangesAsync();
            Assert.Equal(hasExistingTopics ? 3 : 1, next.Id);
            Assert.False(next.IsPublished);
            Assert.Equal(next.Id, Assert.Single(next.TopicTags).TopicId);

            db.Topics.Add(new Topic { Name = "次のお題", ImageBlobName = "next.png", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            Assert.Equal(next.Id + 1, await db.Topics.IgnoreQueryFilters().MaxAsync(topic => topic.Id));
        }
        finally
        {
            // このテストで生成した名前のスキーマだけを片付ける。
            await using var drop = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
