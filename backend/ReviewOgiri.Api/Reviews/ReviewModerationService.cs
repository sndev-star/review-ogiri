using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

public enum ReviewModerationStatus { Success, NotFound, Conflict }

/// <summary>レビューの公開状態と運営の操作履歴を一緒に保存する。</summary>
public sealed class ReviewModerationService(ReviewOgiriDbContext db)
{
    /// <summary>理由があれば非公開、なければ再公開する。存在しない対象と状態・版の競合を区別する。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="adminId">認証・認可済みの管理者ID。</param>
    /// <param name="reason">非公開の理由。再公開の場合はnull。</param>
    /// <param name="expected">非公開時は本文の更新日時、再公開時は非公開にした日時。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>操作の結果。</returns>
    public async Task<ReviewModerationStatus> ChangeAsync(int id, string adminId, string? reason,
        DateTimeOffset? expected, CancellationToken cancellationToken)
    {
        var topicId = await db.Reviews.IgnoreQueryFilters().Where(review => review.Id == id)
            .Select(review => (int?)review.TopicId).SingleOrDefaultAsync(cancellationToken);
        if (topicId is null) return ReviewModerationStatus.NotFound;

        // 既存の編集・削除・投票と同じ順でロックし、お題の公開状態とレビューの版を確定する。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var topic = await db.Topics.FromSqlInterpolated(
                $"SELECT * FROM \"Topics\" WHERE \"Id\" = {topicId.Value} AND \"DeletedAt\" IS NULL AND \"IsPublished\" = TRUE FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (topic is null) return ReviewModerationStatus.Conflict;
        var review = await db.Reviews.FromSqlInterpolated($"SELECT * FROM \"Reviews\" WHERE \"Id\" = {id} FOR UPDATE")
            .IgnoreQueryFilters().SingleOrDefaultAsync(cancellationToken);
        if (review is null) return ReviewModerationStatus.NotFound;

        var hiding = reason is not null;
        if (hiding ? review.HiddenAt is not null || review.UpdatedAt != expected
            : review.HiddenAt is null || review.HiddenAt != expected)
            return ReviewModerationStatus.Conflict;

        // 本文・票・投稿枠を維持し、公開状態と操作履歴だけを原子的に更新する。
        var now = DateTimeOffset.UtcNow;
        review.HiddenAt = hiding ? now : null;
        db.ReviewModerationEvents.Add(new ReviewModerationEvent { ReviewId = id, AdminId = adminId, OccurredAt = now, Reason = reason });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ReviewModerationStatus.Success;
    }
}
