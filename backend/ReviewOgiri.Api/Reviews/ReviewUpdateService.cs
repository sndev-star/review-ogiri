using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>共通の本文入力と、編集開始時の更新日時を受け取る。</summary>
public sealed class UpdateReviewRequest : CreateReviewRequest
{
    // 未編集のレビューはnull。項目の送信自体は必須にして競合検出の省略を防ぐ。
    [JsonRequired]
    public DateTimeOffset? ExpectedUpdatedAt { get; init; }
}

public enum ReviewUpdateStatus { Updated, Invalid, NotFound, Forbidden, Conflict }
public sealed record ReviewUpdateResult(ReviewUpdateStatus Status, Dictionary<string, string[]>? Errors = null);

/// <summary>本人確認・入力検証・競合検出を行い、既存レビューを更新する。</summary>
public sealed class ReviewUpdateService(ReviewOgiriDbContext db)
{
    /// <summary>公開中のお題の本人レビューのみを更新し、投稿日と投稿者・お題を保持する。</summary>
    /// <param name="id">更新するレビューID。</param>
    /// <param name="authorId">Controllerが確認した本人ID。</param>
    /// <param name="request">入力と編集開始時の更新日時。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>更新成功、入力不備、非公開・存在なし、他人の投稿、編集競合の結果。</returns>
    public async Task<ReviewUpdateResult> UpdateAsync(int id, string authorId,
        UpdateReviewRequest request, CancellationToken cancellationToken)
    {
        var review = await db.Reviews.AsNoTracking().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (review is null) return new(ReviewUpdateStatus.NotFound);
        if (review.AuthorId != authorId) return new(ReviewUpdateStatus.Forbidden);
        var (title, body, errors) = request.ValidateInput();
        if (errors.Count > 0) return new(ReviewUpdateStatus.Invalid, errors);

        // 更新完了までお題行を共有ロックし、途中の削除・非公開化との競合を防ぐ。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var topic = await db.Topics.FromSqlInterpolated(
            $"SELECT * FROM \"Topics\" WHERE \"Id\" = {review.TopicId} AND \"DeletedAt\" IS NULL AND \"IsPublished\" = TRUE FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (topic is null) return new(ReviewUpdateStatus.NotFound);
        var now = DateTimeOffset.UtcNow;
        var expected = request.ExpectedUpdatedAt?.ToUniversalTime();
        // 更新日時の一致をUPDATE条件に含め、複数タブ・同時保存による古い内容での上書きを防ぐ。
        var updated = await db.Reviews.Where(value => value.Id == id && value.AuthorId == authorId
                && value.UpdatedAt == expected)
            .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.Rating, request.Rating!.Value)
                .SetProperty(value => value.Title, title).SetProperty(value => value.Body, body)
                .SetProperty(value => value.UpdatedAt, now), cancellationToken);
        if (updated == 0) return new(ReviewUpdateStatus.Conflict);
        await transaction.CommitAsync(cancellationToken);
        return new(ReviewUpdateStatus.Updated);
    }
}
