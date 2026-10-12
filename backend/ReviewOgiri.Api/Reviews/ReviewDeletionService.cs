using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>削除確認時の更新日時を受け取る。未編集のnullも明示的な送信を必須とする。</summary>
public sealed class DeleteReviewRequest
{
    [JsonRequired]
    public DateTimeOffset? ExpectedUpdatedAt { get; init; }
}

public enum ReviewDeletionStatus { Deleted, NotFound, Forbidden, Conflict }

/// <summary>本人確認・公開状態・編集競合を検証してレビューを削除する。</summary>
public sealed class ReviewDeletionService(ReviewOgiriDbContext db)
{
    /// <summary>本人の公開レビューを物理削除し、同じお題への再投稿を可能にする。</summary>
    /// <param name="id">削除するレビューID。</param>
    /// <param name="authorId">Controllerが確認した本人ID。</param>
    /// <param name="request">編集画面で取得した更新日時。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>削除成功、未存在・非公開、他人の投稿、編集競合の結果。</returns>
    public async Task<ReviewDeletionStatus> DeleteAsync(int id, string authorId,
        DeleteReviewRequest request, CancellationToken cancellationToken)
    {
        var review = await db.Reviews.AsNoTracking().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (review is null) return ReviewDeletionStatus.NotFound;
        if (review.AuthorId != authorId) return ReviewDeletionStatus.Forbidden;

        // 削除完了までお題行を共有ロックし、お題の削除・非公開化との競合を防ぐ。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var topic = await db.Topics.FromSqlInterpolated(
            $"SELECT * FROM \"Topics\" WHERE \"Id\" = {review.TopicId} AND \"DeletedAt\" IS NULL AND \"IsPublished\" = TRUE FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (topic is null) return ReviewDeletionStatus.NotFound;

        // 古い画面での削除を拒否する。復元はできず、付いた票もDBの外部キーで連動削除される。
        var expected = request.ExpectedUpdatedAt?.ToUniversalTime();
        var deleted = await db.Reviews.Where(value => value.Id == id && value.AuthorId == authorId
                && value.UpdatedAt == expected).ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0) return ReviewDeletionStatus.Conflict;
        await transaction.CommitAsync(cancellationToken);
        return ReviewDeletionStatus.Deleted;
    }
}
