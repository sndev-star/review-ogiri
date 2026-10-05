using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Authorization;

namespace ReviewOgiri.Api.Data;

/// <summary>Identityのユーザー・ロールと、お題・タグの保存設定をまとめる。</summary>
public class ReviewOgiriDbContext(DbContextOptions<ReviewOgiriDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole, string>(options)
{
    public DbSet<Topic> Topics => Set<Topic>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<TopicTag> TopicTags => Set<TopicTag>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(user => user.DisplayName).HasMaxLength(30).IsRequired();
            entity.Property(user => user.Biography).HasMaxLength(300);
        });

        // 管理者アカウントは自動作成せず、権限の種類だけを初期化する。
        builder.Entity<IdentityRole>().HasData(new IdentityRole
        {
            Id = "11cb18f7-65be-4273-b991-c9e8363e6b29",
            Name = AuthorizationPolicies.AdminRole,
            NormalizedName = AuthorizationPolicies.AdminRole.ToUpperInvariant(),
            ConcurrencyStamp = "38098bba-60e2-40de-b62c-cf7534012d62"
        });

        builder.Entity<Topic>(entity =>
        {
            // 同時登録でもIDが重複しないよう、連番の採番はDBに任せる。
            entity.Property(topic => topic.Id).UseIdentityByDefaultColumn();
            entity.Property(topic => topic.Name).HasMaxLength(50).IsRequired();
            // 削除済みのお題名は再利用できるよう、公開中のお題だけで重複を防ぐ。
            entity.HasIndex(topic => topic.Name).IsUnique().HasFilter("\"DeletedAt\" IS NULL");
            entity.Property(topic => topic.ImageBlobName).IsRequired();
            entity.Property(topic => topic.CreatedAt).HasDefaultValueSql("now()");
            // 通常の参照では論理削除済みのお題を表示しない。DB上の行は残す。
            entity.HasQueryFilter(topic => topic.DeletedAt == null);
        });

        builder.Entity<Tag>(entity =>
        {
            entity.Property(tag => tag.Name).HasMaxLength(50).IsRequired();
            entity.HasIndex(tag => tag.Name).IsUnique();
        });

        builder.Entity<TopicTag>(entity =>
        {
            entity.HasKey(topicTag => new { topicTag.TopicId, topicTag.TagId });
            // お題だけが非表示でも関連付けが公開クエリに残らないよう揃える。
            entity.HasQueryFilter(topicTag => topicTag.Topic.DeletedAt == null);
            entity.HasOne(topicTag => topicTag.Topic)
                .WithMany(topic => topic.TopicTags)
                .HasForeignKey(topicTag => topicTag.TopicId);
            entity.HasOne(topicTag => topicTag.Tag)
                .WithMany(tag => tag.TopicTags)
                .HasForeignKey(topicTag => topicTag.TagId);
        });
    }
}
