using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Authorization;

namespace ReviewOgiri.Api.Data;

/// <summary>Identityのユーザー・ロールと、お題・タグ・レビュー・票の保存設定をまとめる。</summary>
public class ReviewOgiriDbContext(DbContextOptions<ReviewOgiriDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole, string>(options)
{
    public DbSet<Topic> Topics => Set<Topic>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<TopicTag> TopicTags => Set<TopicTag>();

    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ReviewModerationEvent> ReviewModerationEvents => Set<ReviewModerationEvent>();

    public DbSet<ReviewHelpfulVote> ReviewHelpfulVotes => Set<ReviewHelpfulVote>();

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
            // 非公開も重複判定に含め、削除済みのお題名だけを再利用できるようにする。
            entity.HasIndex(topic => topic.Name).IsUnique().HasFilter("\"DeletedAt\" IS NULL");
            entity.Property(topic => topic.ImageBlobName).IsRequired();
            entity.Property(topic => topic.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(topic => topic.IsPublished).HasDefaultValue(false);
            // 公開用の参照では非公開・削除済みのお題を除外する。DB上の行は残す。
            entity.HasQueryFilter(topic => topic.DeletedAt == null && topic.IsPublished);
        });

        builder.Entity<Tag>(entity =>
        {
            entity.Property(tag => tag.Name).HasMaxLength(50).IsRequired();
            entity.HasIndex(tag => tag.Name).IsUnique();
        });

        builder.Entity<Review>(entity =>
        {
            entity.Property(review => review.Id).UseIdentityByDefaultColumn();
            entity.Property(review => review.AuthorId).IsRequired(false);
            entity.Property(review => review.Title).HasMaxLength(50).IsRequired();
            entity.Property(review => review.Body).HasMaxLength(3000).IsRequired();
            entity.Property(review => review.CreatedAt).HasDefaultValueSql("now()");
            // アカウント投稿は同じお題に1件。PostgreSQLではNULL同士は重複扱いにならず、ゲストは複数投稿できる。
            entity.HasIndex(review => new { review.TopicId, review.AuthorId }).IsUnique();
            entity.ToTable("Reviews", table =>
            {
                table.HasCheckConstraint("CK_Reviews_Rating", "\"Rating\" BETWEEN 1 AND 5");
                table.HasCheckConstraint("CK_Reviews_Title_NotBlank", "length(btrim(\"Title\", E' \\t\\n\\r')) > 0");
                table.HasCheckConstraint("CK_Reviews_Body_NotBlank", "length(btrim(\"Body\", E' \\t\\n\\r')) > 0");
            });
            // お題は論理削除、退会ユーザーは識別子を残す。物理削除によるレビュー消失を防ぐ。
            entity.HasOne(review => review.Topic).WithMany().HasForeignKey(review => review.TopicId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(review => review.Author).WithMany().HasForeignKey(review => review.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
            // 非公開レビューは投稿枠を残し、通常の公開取得・集計・本人操作から除外する。
            entity.HasQueryFilter(review => review.HiddenAt == null && review.Topic.DeletedAt == null && review.Topic.IsPublished);
        });

        builder.Entity<ReviewModerationEvent>(entity =>
        {
            entity.Property(value => value.Reason).HasMaxLength(500);
            entity.HasIndex(value => new { value.ReviewId, value.Id });
            // 本人による物理削除後も運営の操作履歴は参照IDとともに残す。
        });

        builder.Entity<ReviewHelpfulVote>(entity =>
        {
            entity.Property(vote => vote.Id).UseIdentityByDefaultColumn();
            entity.Property(vote => vote.VoterId).IsRequired();
            entity.Property(vote => vote.CreatedAt).HasDefaultValueSql("now()");
            // 同時投票でも1人1票を守る。取消後は同じ組み合わせで再投票できる。
            entity.HasIndex(vote => new { vote.ReviewId, vote.VoterId }).IsUnique();
            // レビューの物理削除と票の削除をDBで一体化し、孤立した票を残さない。
            entity.HasOne(vote => vote.Review).WithMany().HasForeignKey(vote => vote.ReviewId)
                .OnDelete(DeleteBehavior.Cascade);
            // 退会は論理的な無効化と票の明示削除で扱い、不用意なユーザー削除を防ぐ。
            entity.HasOne(vote => vote.Voter).WithMany().HasForeignKey(vote => vote.VoterId)
                .OnDelete(DeleteBehavior.Restrict);
            // レビューやお題を非公開にしても票を保持し、通常の取得・集計からだけ除く。
            entity.HasQueryFilter(vote => vote.Review.HiddenAt == null && vote.Review.Topic.DeletedAt == null && vote.Review.Topic.IsPublished);
        });

        builder.Entity<TopicTag>(entity =>
        {
            entity.HasKey(topicTag => new { topicTag.TopicId, topicTag.TagId });
            // お題だけが非表示でも関連付けが公開クエリに残らないよう揃える。
            entity.HasQueryFilter(topicTag => topicTag.Topic.DeletedAt == null && topicTag.Topic.IsPublished);
            entity.HasOne(topicTag => topicTag.Topic)
                .WithMany(topic => topic.TopicTags)
                .HasForeignKey(topicTag => topicTag.TopicId);
            entity.HasOne(topicTag => topicTag.Tag)
                .WithMany(tag => tag.TopicTags)
                .HasForeignKey(topicTag => topicTag.TagId);
        });
    }
}
